using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Loans are created by signing the credit agreement for an approved application; they are never created or deleted
// directly. Staff see every loan; an Applicant sees only their own and cannot change status.
[Route("api/[controller]")]
public class LoansController(AppDbContext db, IAccess access) : ApiControllerBase
{
    private IQueryable<Loan> Loans =>
        db.Loans.Include(l => l.Customer).Include(l => l.LoanProduct).Include(l => l.Schedule);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<LoanResponse>>> GetAll(
        [FromQuery] int? customerId, [FromQuery] LoanStatus? status, [FromQuery] bool? inArrears, CancellationToken ct)
    {
        var query = Loans.AsNoTracking();
        if (!access.IsStaff)
        {
            var ownId = await access.CustomerIdAsync(ct);
            query = query.Where(l => l.CustomerId == ownId);
        }
        else if (customerId is not null) query = query.Where(l => l.CustomerId == customerId);
        if (status is not null) query = query.Where(l => l.Status == status);

        var today = Today;
        var loans = (await query.OrderByDescending(l => l.CreatedAt).ToListAsync(ct))
            .Select(l => LoanResponse.From(l, today));
        if (inArrears is not null) loans = loans.Where(l => (l.ArrearsAmount > 0) == inArrears);

        return Ok(loans.ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<LoanResponse>> Get(int id, CancellationToken ct)
    {
        var loan = await Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
        if (loan is null || !await access.CanAccessCustomerAsync(loan.CustomerId, ct)) return NotFound();
        return LoanResponse.From(loan, Today);
    }

    [HttpGet("{id:int}/schedule")]
    public async Task<ActionResult<IEnumerable<ScheduleResponse>>> GetSchedule(int id, CancellationToken ct)
    {
        var customerId = await db.Loans.AsNoTracking().Where(l => l.Id == id).Select(l => (int?)l.CustomerId).FirstOrDefaultAsync(ct);
        if (customerId is null || !await access.CanAccessCustomerAsync(customerId.Value, ct)) return NotFound();

        var schedule = await db.RepaymentSchedules.AsNoTracking()
            .Where(s => s.LoanId == id).OrderBy(s => s.InstallmentNumber).ToListAsync(ct);
        var today = Today;
        return Ok(schedule.Select(s => ScheduleResponse.From(s, today)));
    }

    // Every change goes through the loan state machine, which checks the role, the enforcement hold, the notice and the
    // approvals, and writes the state history. Settled is set by payments.
    [Authorize(Roles = Roles.Staff)]
    [HttpPost("{id:int}/status")]
    public async Task<ActionResult<LoanResponse>> UpdateStatus(int id, LoanStatusRequest request, [FromServices] CollectionsService collections, CancellationToken ct)
    {
        if (!await db.Loans.AnyAsync(l => l.Id == id, ct)) return NotFound();

        var target = request.Status!.Value;
        if (string.IsNullOrWhiteSpace(request.Reason))
            return Invalid(nameof(request.Reason), $"A reason is required to change a loan to {target}.");

        var moved = await collections.TransitionAsync(id, target, request.Reason, null, access.IsInRole(Roles.ComplianceOfficer), false, ct);
        if (!moved.Ok) return Problem(statusCode: moved.Status, detail: moved.Error);

        var loan = await Loans.AsNoTracking().FirstAsync(l => l.Id == id, ct);
        return LoanResponse.From(loan, Today);
    }
    private async Task<ObjectResult?> TrySave(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConflictProblem("The loan was modified by another request. Reload it and try again.");
        }
    }
}
