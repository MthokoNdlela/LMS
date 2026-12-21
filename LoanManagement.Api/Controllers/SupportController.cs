using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LoanManagement.Api.Controllers;

public record SupportReasonRequest([Required, StringLength(500)] string Reason);
public record SupportResendRequest(bool Mobile, [Required, StringLength(500)] string Reason);
public record SupportNoteRequest([Required, StringLength(2000)] string Text, [Required, StringLength(500)] string Reason);
public record SupportIdentityRequest([Required, StringLength(80)] string Method, [Required, StringLength(500)] string Reason);
public record SupportCreateRequest(
    [Required, StringLength(20)] string Kind, int? LoanId, int? ApplicationId, [StringLength(100)] string? Category, [StringLength(4000)] string? Description,
    bool ConsumerConfirmed, [Required, StringLength(500)] string Reason);

// Requirement 10.14: help for a customer who phones or emails. Staff work through these actions under their own names, each with a
// reason. There is no way to sign in as the customer. Applicants are refused by the role check on the whole class.
[Authorize(Roles = Roles.Support)]
[Route("api/support")]
public class SupportController(SupportService support) : ApiControllerBase
{
    [HttpGet("search")]
    public async Task<ActionResult> Search([FromQuery] string? q, CancellationToken ct) => FromResult(await support.SearchAsync(q, ct));

    [HttpGet("customers/{customerId:int}")]
    public async Task<ActionResult> Overview(int customerId, CancellationToken ct) => FromResult(await support.OverviewAsync(customerId, ct));

    [HttpGet("stuck")]
    public async Task<ActionResult> Stuck([FromQuery] int? unverifiedDays, [FromQuery] int? draftIdleDays, CancellationToken ct) =>
        Ok(await support.StuckAsync(unverifiedDays, draftIdleDays, ct));

    [Authorize(Roles = Roles.SupportAct)]
    [HttpPost("customers/{customerId:int}/unlock")]
    public async Task<ActionResult> Unlock(int customerId, SupportReasonRequest r, CancellationToken ct) => FromResult(await support.UnlockAsync(customerId, r.Reason, ct));

    [Authorize(Roles = Roles.SupportAct)]
    [HttpPost("customers/{customerId:int}/resend-verification")]
    public async Task<ActionResult> Resend(int customerId, SupportResendRequest r, CancellationToken ct) =>
        FromResult(await support.ResendVerificationAsync(customerId, r.Mobile, r.Reason, ct));

    [Authorize(Roles = Roles.SupportAct)]
    [HttpPost("customers/{customerId:int}/recovery-code")]
    public async Task<ActionResult> Recovery(int customerId, SupportReasonRequest r, CancellationToken ct) => FromResult(await support.SendRecoveryAsync(customerId, r.Reason, ct));

    [Authorize(Roles = Roles.SupportAct)]
    [HttpPost("customers/{customerId:int}/notes")]
    public async Task<ActionResult> Note(int customerId, SupportNoteRequest r, CancellationToken ct) => FromResult(await support.AddNoteAsync(customerId, r.Text, r.Reason, ct));

    [Authorize(Roles = Roles.SupportAct)]
    [HttpPost("customers/{customerId:int}/requests")]
    public async Task<ActionResult> CreateRequest(int customerId, SupportCreateRequest r, CancellationToken ct) =>
        FromResult(await support.CreateRequestAsync(customerId, r.Kind, r.LoanId, r.ApplicationId, r.Category, r.Description, r.ConsumerConfirmed, r.Reason, ct));

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("customers/{customerId:int}/confirm-identity")]
    public async Task<ActionResult> ConfirmIdentity(int customerId, SupportIdentityRequest r, CancellationToken ct) =>
        FromResult(await support.ConfirmIdentityAsync(customerId, r.Method, r.Reason, ct));
}
