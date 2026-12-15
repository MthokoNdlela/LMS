using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Requirement 5.5: the delivery register, the address for notices, and replacement copies of an agreement.
// Also the settlement value of a loan, which a consumer sees before they top up or refinance (3.8).
[Route("api")]
public class DeliveriesController(AppDbContext db, IAccess access, IDelivery delivery, ICurrentUser user) : ApiControllerBase
{
    [HttpGet("customers/{customerId:int}/deliveries")]
    public async Task<ActionResult<IEnumerable<DeliveryResponse>>> GetDeliveries(int customerId, CancellationToken ct)
    {
        if (!await access.CanAccessCustomerAsync(customerId, ct)) return NotFound();

        var list = await db.DeliveryRecords.AsNoTracking().Where(d => d.CustomerId == customerId).OrderByDescending(d => d.SentAt).ToListAsync(ct);
        return Ok(list.Select(DeliveryResponse.From));
    }

    [HttpGet("customers/{customerId:int}/notice-addresses")]
    public async Task<ActionResult<IEnumerable<NoticeAddressResponse>>> GetAddresses(int customerId, CancellationToken ct)
    {
        if (!await access.CanAccessCustomerAsync(customerId, ct)) return NotFound();

        var list = await db.NoticeAddresses.AsNoTracking().Where(a => a.CustomerId == customerId)
            .OrderByDescending(a => a.RecordedAt).ThenByDescending(a => a.Id).ToListAsync(ct);
        return Ok(list.Select(NoticeAddressResponse.From));
    }

    // A new address given by the consumer in writing or by email replaces the address in the agreement for legal notices.
    [Authorize(Roles = Roles.Staff)]
    [HttpPost("customers/{customerId:int}/notice-addresses")]
    public async Task<ActionResult<NoticeAddressResponse>> AddAddress(int customerId, NoticeAddressRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return NotFound();
        if (request.Source == AddressSource.Agreement)
            return Invalid(nameof(request.Source), "Choose written request or email. The agreement address is recorded when the agreement is signed.");

        var address = new NoticeAddress { Customer = customer, Address = request.Address.Trim(), Source = request.Source!.Value, RecordedBy = user.Username };
        db.NoticeAddresses.Add(address);
        db.Audit("NoticeAddress.Recorded", address, $"{address.Source}");
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetAddresses), new { customerId }, NoticeAddressResponse.From(address));
    }

    // One free replacement copy within a year of the original delivery.
    [HttpPost("loan-applications/{applicationId:int}/agreement/copy")]
    public async Task<ActionResult<DeliveryResponse>> ReplacementCopy(int applicationId, CancellationToken ct)
    {
        var agreement = await db.CreditAgreements.Include(a => a.LoanApplication).ThenInclude(a => a.Customer)
            .Where(a => a.LoanApplicationId == applicationId && a.Status == AgreementStatus.Signed)
            .OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);
        if (agreement is null || !await access.CanAccessCustomerAsync(agreement.LoanApplication.CustomerId, ct)) return NotFound();

        var outcome = await delivery.SendReplacementAgreementCopyAsync(agreement, ct);
        if (!outcome.Allowed) return ConflictProblem(outcome.Reason!);

        await db.SaveChangesAsync(ct);
        return DeliveryResponse.From(outcome.Record!);
    }

    // What it would cost to settle a loan today.
    [HttpGet("loans/{loanId:int}/settlement")]
    public async Task<ActionResult<SettlementResponse>> Settlement(int loanId, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null || !await access.CanAccessCustomerAsync(loan.CustomerId, ct)) return NotFound();

        var s = SettlementCalculator.Calculate(loan.Schedule, Today);
        return new SettlementResponse(loan.Id, loan.LoanNumber, s.Value, s.Principal, s.InterestAndFeesDue, s.UnearnedWaived);
    }
}
