using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Payments are append-only: they are allocated to the schedule when received and are never edited or deleted. A mistake
// is corrected by reversing the payment, which keeps the original and its reversal on the record.
// Only Finance records them; an Applicant can view the payments on their own loans.
[Route("api/[controller]")]
public class PaymentsController(AppDbContext db, IAccess access, IPaymentService payments) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<PaymentResponse>>> GetAll([FromQuery] int? loanId, CancellationToken ct)
    {
        var query = db.Payments.AsNoTracking();
        if (!access.IsStaff)
        {
            var ownId = await access.CustomerIdAsync(ct);
            query = query.Where(p => p.Loan.CustomerId == ownId);
        }
        if (loanId is not null) query = query.Where(p => p.LoanId == loanId);

        var list = await query.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).ToListAsync(ct);
        return Ok(list.Select(p => Present(p)));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PaymentResponse>> Get(int id, CancellationToken ct)
    {
        var payment = await db.Payments.AsNoTracking()
            .Include(p => p.Loan)
            .Include(p => p.Allocations).ThenInclude(a => a.RepaymentSchedule)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
        if (payment is null || !await access.CanAccessCustomerAsync(payment.Loan.CustomerId, ct)) return NotFound();
        return Present(payment, includeAllocations: true);
    }

    [Authorize(Roles = Roles.FinanceTeam)]
    [HttpPost]
    public async Task<ActionResult<PaymentResponse>> Create(PaymentRequest request, CancellationToken ct)
    {
        var result = await payments.RecordAsync(request.LoanId, request.Amount, request.PaymentDate ?? Today, request.Method, request.Reference, ct);
        if (result.Value is null) return Problem(statusCode: result.Status, detail: result.Error);

        var saved = await db.Payments.AsNoTracking().Include(p => p.Allocations).ThenInclude(a => a.RepaymentSchedule)
            .FirstAsync(p => p.Id == result.Value.Id, ct);
        return CreatedAtAction(nameof(Get), new { id = saved.Id }, PaymentResponse.From(saved, includeAllocations: true));
    }

    // For a returned debit order or a payment captured in error. The loan is recalculated without it.
    [Authorize(Roles = Roles.FinanceTeam)]
    [HttpPost("{id:int}/reverse")]
    public async Task<ActionResult<PaymentResponse>> Reverse(int id, ReversePaymentRequest request, CancellationToken ct)
    {
        var result = await payments.ReverseAsync(id, request.Reason, ct);
        if (result.Value is null) return Problem(statusCode: result.Status, detail: result.Error);
        return PaymentResponse.From(result.Value);
    }

    // Applicants see their payments but not which staff member captured them.
    private PaymentResponse Present(Payment payment, bool includeAllocations = false)
    {
        var response = PaymentResponse.From(payment, includeAllocations);
        return access.IsStaff ? response : response with { ReceivedBy = null };
    }
}

public class ReversePaymentRequest
{
    [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.StringLength(500)]
    public string Reason { get; set; } = string.Empty;
}
