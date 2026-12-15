using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Identity verification records (requirement 2.4) and debt review status (requirement 2.3). Both are set by staff
// from a check or a notice; viewing or changing either is written to the audit log.
[Authorize(Roles = Roles.Staff)]
[Route("api/customers/{customerId:int}")]
public class CustomerComplianceController(AppDbContext db, ICurrentUser user) : ApiControllerBase
{
    [HttpGet("identity-verifications")]
    public async Task<ActionResult<IEnumerable<IdentityVerificationResponse>>> GetVerifications(int customerId, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct)) return NotFound();

        var items = await db.IdentityVerifications.AsNoTracking().Where(v => v.CustomerId == customerId)
            .OrderByDescending(v => v.VerifiedAt).ThenByDescending(v => v.Id).ToListAsync(ct);

        db.AuditRead(nameof(IdentityVerification), customerId);
        await db.SaveChangesAsync(ct);
        return Ok(items.Select(IdentityVerificationResponse.From));
    }

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("identity-verifications")]
    public async Task<ActionResult<IdentityVerificationResponse>> Verify(int customerId, IdentityVerificationRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return NotFound();

        var verification = new IdentityVerification
        {
            Customer = customer,
            Method = request.Method.Trim(),
            Result = request.Result!.Value,
            VerifiedBy = user.Username,
            Notes = request.Notes?.Trim()
        };
        db.IdentityVerifications.Add(verification);
        db.Audit("IdentityVerification.Recorded", verification, $"{verification.Method}: {verification.Result}");
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetVerifications), new { customerId }, IdentityVerificationResponse.From(verification));
    }

    // Recording a Form 17.1 or 17.2 notice sets the status, and a Form 19 clearance certificate clears it. The status
    // blocks automatic approval and, while it is applied, under review or re-arranged, any new loan.
    [Authorize(Roles = Roles.Credit)]
    [HttpPost("debt-review")]
    public async Task<ActionResult<CustomerResponse>> SetDebtReview(int customerId, DebtReviewRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return NotFound();

        var status = request.Status!.Value;
        var source = request.Source!.Value;
        if (status == DebtReviewStatus.Cleared && source != DebtReviewSource.Form19Clearance)
            return Invalid(nameof(request.Source), "A debt review is only cleared by a Form 19 clearance certificate.");
        if (source == DebtReviewSource.Form19Clearance && status != DebtReviewStatus.Cleared)
            return Invalid(nameof(request.Status), "A Form 19 clearance certificate sets the status to cleared.");

        var before = customer.DebtReviewStatus;
        customer.DebtReviewStatus = status;
        customer.DebtReviewDate = request.Date;
        customer.DebtReviewSource = source;
        customer.DebtReviewReference = request.Reference?.Trim();
        customer.UpdatedAt = DateTime.UtcNow;
        db.Audit("Customer.DebtReviewChanged", customer, $"{before} -> {status} ({source}); ref {customer.DebtReviewReference ?? "none"}");
        await db.SaveChangesAsync(ct);
        return CustomerResponse.From(customer);
    }
}
