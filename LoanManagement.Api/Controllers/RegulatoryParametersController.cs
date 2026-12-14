using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Every legal and policy number lives here. A change is proposed by one user and has to be approved by another
// (maker-checker); approved versions are never edited, so the history of what applied when stays intact.
[Authorize(Roles = Roles.Staff)]
[Route("api/regulatory-parameters")]
public class RegulatoryParametersController(
    AppDbContext db, IRegulatoryParameters parameters, ICurrentUser user) : ApiControllerBase
{
    // The values in force on a date (today by default), plus what still blocks production lending.
    [HttpGet]
    public async Task<ActionResult<ParameterOverviewResponse>> GetCurrent([FromQuery] DateOnly? asAt, CancellationToken ct)
    {
        var date = asAt ?? Today;
        var current = await parameters.CurrentAsync(date, ct);
        var issues = await parameters.BlockingIssuesAsync(date, ct);
        return new ParameterOverviewResponse(date, current.Select(ParameterResponse.From).ToList(), issues);
    }

    [HttpGet("pending")]
    public async Task<ActionResult<IEnumerable<ParameterResponse>>> GetPending(CancellationToken ct)
    {
        var rows = await db.RegulatoryParameters.AsNoTracking().Where(p => p.Status == ParameterStatus.PendingApproval)
            .OrderBy(p => p.ProposedAt).ToListAsync(ct);
        return Ok(rows.Select(ParameterResponse.From));
    }

    [HttpGet("{key}/history")]
    public async Task<ActionResult<IEnumerable<ParameterResponse>>> GetHistory(string key, CancellationToken ct)
    {
        var rows = await db.RegulatoryParameters.AsNoTracking().Where(p => p.Key == key)
            .OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.Id).ToListAsync(ct);
        if (rows.Count == 0) return NotFound();
        return Ok(rows.Select(ParameterResponse.From));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("propose")]
    public async Task<ActionResult<ParameterResponse>> Propose(ParameterProposalRequest request, CancellationToken ct)
    {
        var template = await db.RegulatoryParameters.AsNoTracking().Where(p => p.Key == request.Key)
            .OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.Id).FirstOrDefaultAsync(ct);
        if (template is null) return NotFound();

        var error = ParameterValues.Validate(template.ValueType, request.Value);
        if (error is not null) return Invalid(nameof(request.Value), error);

        var effectiveFrom = request.EffectiveFrom!.Value;
        if (effectiveFrom < Today)
            return Invalid(nameof(request.EffectiveFrom), "A change cannot take effect in the past.");

        if (await db.RegulatoryParameters.AnyAsync(
                p => p.Key == request.Key && p.Status == ParameterStatus.PendingApproval, ct))
            return ConflictProblem("A change to this parameter is already waiting for approval.");

        var proposal = new RegulatoryParameter
        {
            Key = template.Key, Name = template.Name, Category = template.Category, ValueType = template.ValueType,
            Unit = template.Unit, IsMandatory = template.IsMandatory,
            Value = request.Value.Trim(),
            LegalSource = string.IsNullOrWhiteSpace(request.LegalSource) ? template.LegalSource : request.LegalSource.Trim(),
            Verification = request.Verification!.Value,
            EffectiveFrom = effectiveFrom,
            Status = ParameterStatus.PendingApproval,
            ProposedBy = user.Username, ProposedByUserId = user.UserId, ProposedAt = DateTime.UtcNow,
            ChangeReason = request.ChangeReason.Trim()
        };
        db.RegulatoryParameters.Add(proposal);
        db.Audit("RegulatoryParameter.Proposed", proposal, $"{proposal.Key} = {proposal.Value} from {effectiveFrom:yyyy-MM-dd}",
            request.ChangeReason);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetHistory), new { key = proposal.Key }, ParameterResponse.From(proposal));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("{id:int}/approve")]
    public async Task<ActionResult<ParameterResponse>> Approve(int id, ReviewRequest request, CancellationToken ct)
    {
        var proposal = await db.RegulatoryParameters.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (proposal is null) return NotFound();
        if (proposal.Status != ParameterStatus.PendingApproval) return ConflictProblem("This change has already been reviewed.");
        if (SameUser(proposal)) return ConflictProblem("A change must be approved by a different user from the one who proposed it.");
        if (proposal.EffectiveFrom < Today) return ConflictProblem("The effective date has passed. Propose the change again with a current date.");

        var versions = await db.RegulatoryParameters
            .Where(p => p.Key == proposal.Key && p.Status == ParameterStatus.Approved).ToListAsync(ct);
        if (versions.Any(v => v.EffectiveFrom == proposal.EffectiveFrom))
            return ConflictProblem("Another approved version already starts on this date.");

        // The version in force on that date now ends where this one begins; a later approved version ends this one.
        foreach (var earlier in versions.Where(v => v.EffectiveFrom < proposal.EffectiveFrom &&
                                                    (v.EffectiveTo is null || v.EffectiveTo > proposal.EffectiveFrom)))
            earlier.EffectiveTo = proposal.EffectiveFrom;

        proposal.EffectiveTo = versions.Where(v => v.EffectiveFrom > proposal.EffectiveFrom)
            .Select(v => (DateOnly?)v.EffectiveFrom).Min();

        proposal.Status = ParameterStatus.Approved;
        Review(proposal, request.Note);
        db.Audit("RegulatoryParameter.Approved", proposal, $"{proposal.Key} = {proposal.Value} from {proposal.EffectiveFrom:yyyy-MM-dd}",
            request.Note);
        await db.SaveChangesAsync(ct);
        return ParameterResponse.From(proposal);
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("{id:int}/reject")]
    public async Task<ActionResult<ParameterResponse>> Reject(int id, ReviewRequest request, CancellationToken ct)
    {
        var proposal = await db.RegulatoryParameters.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (proposal is null) return NotFound();
        if (proposal.Status != ParameterStatus.PendingApproval) return ConflictProblem("This change has already been reviewed.");
        if (string.IsNullOrWhiteSpace(request.Note)) return Invalid(nameof(request.Note), "Give a reason for rejecting the change.");

        proposal.Status = ParameterStatus.Rejected;
        Review(proposal, request.Note);
        db.Audit("RegulatoryParameter.Rejected", proposal, $"{proposal.Key} = {proposal.Value}", request.Note);
        await db.SaveChangesAsync(ct);
        return ParameterResponse.From(proposal);
    }

    private bool SameUser(RegulatoryParameter proposal) =>
        proposal.ProposedByUserId is not null && proposal.ProposedByUserId == user.UserId;

    private void Review(RegulatoryParameter proposal, string? note)
    {
        proposal.ReviewedBy = user.Username;
        proposal.ReviewedAt = DateTime.UtcNow;
        proposal.ReviewNote = note?.Trim();
    }
}
