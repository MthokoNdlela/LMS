using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// The evidence behind a decision: every assessment and every decision, with the rule-by-rule explain view.
// Staff only: assessments hold income details and the credit bureau result. Assessments are created by the
// system when an application is submitted or reassessed, never typed in by hand.
[Authorize(Roles = Roles.Staff)]
[Route("api/loan-applications/{applicationId:int}")]
public class AffordabilityAssessmentsController(AppDbContext db) : ApiControllerBase
{
    [HttpGet("assessments")]
    public async Task<ActionResult<IEnumerable<AssessmentResponse>>> GetAssessments(int applicationId, CancellationToken ct)
    {
        if (!await db.LoanApplications.AnyAsync(a => a.Id == applicationId, ct)) return NotFound();

        var assessments = await db.AffordabilityAssessments.AsNoTracking()
            .Where(a => a.LoanApplicationId == applicationId)
            .OrderByDescending(a => a.AssessedAt).ThenByDescending(a => a.Id)
            .ToListAsync(ct);
        return Ok(assessments.Select(AssessmentResponse.From));
    }

    [HttpGet("decisions")]
    public async Task<ActionResult<IEnumerable<DecisionResponse>>> GetDecisions(int applicationId, CancellationToken ct)
    {
        if (!await db.LoanApplications.AnyAsync(a => a.Id == applicationId, ct)) return NotFound();

        var decisions = await db.DecisionRecords.AsNoTracking()
            .Where(d => d.LoanApplicationId == applicationId)
            .OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id)
            .ToListAsync(ct);
        return Ok(decisions.Select(DecisionResponse.From));
    }
}
