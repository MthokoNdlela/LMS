using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LoanManagement.Api.Controllers;

public record CorrectionRequest([Required, StringLength(FraudService.MaxNote)] string Note);
public record FlagReviewRequest([Required, StringLength(20)] string Kind, bool Confirm, [Required, StringLength(500)] string Note);

// Requirement 10.13. The consumer sees only a neutral message and can send a note. Staff see the reason codes and review
// them; neither side can decline an application from here.
[Route("api/fraud")]
public class FraudController(FraudService fraud, IAccess access) : ApiControllerBase
{
    [Authorize(Roles = Roles.Applicant)]
    [HttpGet("my-checks")]
    public async Task<ActionResult> MyChecks(CancellationToken ct) =>
        await access.CustomerIdAsync(ct) is { } c ? Ok(await fraud.MyChecksAsync(c, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [HttpPost("my-checks/{id:int}/correction")]
    public async Task<ActionResult> Correct(int id, CorrectionRequest r, CancellationToken ct) =>
        await access.CustomerIdAsync(ct) is { } c ? FromResult(await fraud.SubmitCorrectionAsync(c, id, r.Note, ct)) : NotFound();

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("flags")]
    public async Task<ActionResult> Flags([FromQuery] bool openOnly = true, CancellationToken ct = default) => Ok(await fraud.QueueAsync(openOnly, ct));

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("flags/{id:int}/review")]
    public async Task<ActionResult> Review(int id, FlagReviewRequest r, CancellationToken ct) =>
        FromResult(await fraud.ReviewAsync(r.Kind, id, r.Confirm, r.Note, ct));
}
