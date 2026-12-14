using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// The compliance calendar (requirement 1.2): recurring regulatory duties with an owner and a due date.
[Authorize(Roles = Roles.Staff)]
[Route("api/compliance/obligations")]
public class ComplianceObligationsController(AppDbContext db, ICurrentUser user) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ObligationResponse>>> GetAll(CancellationToken ct)
    {
        var items = await db.ComplianceObligations.AsNoTracking().ToListAsync(ct);
        var today = Today;
        return Ok(items
            .OrderBy(o => o.NextDueDate is null).ThenBy(o => o.NextDueDate).ThenBy(o => o.Name)
            .Select(o => ObligationResponse.From(o, today)));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost]
    public async Task<ActionResult<ObligationResponse>> Create(ObligationRequest request, CancellationToken ct)
    {
        var obligation = new ComplianceObligation();
        Apply(obligation, request);
        db.ComplianceObligations.Add(obligation);
        db.Audit("ComplianceObligation.Created", obligation, obligation.Name);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetAll), ObligationResponse.From(obligation, Today));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPut("{id:int}")]
    public async Task<ActionResult<ObligationResponse>> Update(int id, ObligationRequest request, CancellationToken ct)
    {
        var obligation = await db.ComplianceObligations.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (obligation is null) return NotFound();

        var before = obligation.Status;
        Apply(obligation, request);
        db.Audit("ComplianceObligation.Updated", obligation,
            before == obligation.Status ? obligation.Name : $"{obligation.Name}: {before} -> {obligation.Status}");
        await db.SaveChangesAsync(ct);
        return ObligationResponse.From(obligation, Today);
    }

    [Authorize(Roles = Roles.Administrator)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var obligation = await db.ComplianceObligations.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (obligation is null) return NotFound();

        db.Audit("ComplianceObligation.Deleted", obligation, obligation.Name);
        db.ComplianceObligations.Remove(obligation);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private void Apply(ComplianceObligation o, ObligationRequest r)
    {
        o.Name = r.Name.Trim();
        o.LegalSource = r.LegalSource.Trim();
        o.Frequency = r.Frequency!.Value;
        o.DueDateRule = r.DueDateRule.Trim();
        o.NextDueDate = r.NextDueDate;
        o.Owner = r.Owner?.Trim();
        o.Status = r.Status!.Value;
        o.ReminderDaysBefore = r.ReminderDaysBefore;
        o.EvidenceReference = r.EvidenceReference?.Trim();
        o.Notes = r.Notes?.Trim();
        o.LastSubmittedOn = r.LastSubmittedOn;
        o.UpdatedAt = DateTime.UtcNow;
        o.UpdatedBy = user.Username;
    }
}
