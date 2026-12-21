using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LoanManagement.Api.Controllers;

public record PortalBalanceRequest(int LoanId, DateOnly? From, DateOnly? To);
public record PortalSettlementRequest(int LoanId, DateOnly? Date);
public record PortalDisputeRequest(int LoanId, [StringLength(2000)] string? Reasons, List<long>? EntryIds, [Range(0, 1_000_000_000)] decimal DisputedAmount);
public record PortalReasonsRequest(int ApplicationId);
public record PortalCopyRequest([StringLength(60)] string? DocumentKey);
public record PortalPreferenceRequest(PreferenceKind Kind, string? Value, string? Line1, string? Line2, string? City, string? PostalCode, string? Location, string? StepUpToken);
public record PortalMarketingRequest(bool OptOutTelemarketing, bool OptOutListSharing, bool OptOutMassMessages, bool DeclineLimitIncreases);
public record PortalCancelDebitOrderRequest(int LoanId, [StringLength(300)] string? Reason);
public record PortalChangeDebitOrderRequest(int LoanId, bool Agreed, string? WordingVersion, string? StepUpToken);
public record PortalDebtReviewRequest([StringLength(200)] string? CounsellorName, [StringLength(200)] string? CounsellorContact, DateOnly? AppliedOn);
public record PortalComplaintRequest(int? LoanId, [StringLength(100)] string? Category, [StringLength(4000)] string? Description);
public record PortalRestructureRequest(int LoanId, ChangeSubject Subject, [StringLength(2000)] string? Description);

// Requirements 10.9 and 10.11: the signed-in consumer's own account, requests and inbox. Every action starts from the
// caller's own customer record, so another consumer's loans, documents and messages are never reachable. Nothing here
// changes a rate, a fee, the term or the amount borrowed: a restructure is only a request to a credit officer.
[Authorize(Roles = Roles.Applicant)]
[Route("api/portal")]
public class PortalController(PortalService portal, PortalRequestService requests, InboxService inbox, MarketingService marketing, IAccess access) : ApiControllerBase
{
    private async Task<int?> CustomerAsync(CancellationToken ct) => await access.CustomerIdAsync(ct);
    private int UserId => access.UserId ?? 0;

    // ---- Loans ----

    [HttpGet("loans")]
    public async Task<ActionResult> Loans(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? Ok(await portal.LoansAsync(c, ct)) : NotFound();

    [HttpGet("loans/{loanId:int}")]
    public async Task<ActionResult> Loan(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await portal.LoanAsync(c, loanId, ct)) : NotFound();

    [HttpGet("loans/{loanId:int}/schedule")]
    public async Task<ActionResult> Schedule(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await portal.ScheduleAsync(c, loanId, ct)) : NotFound();

    [HttpGet("loans/{loanId:int}/payments")]
    public async Task<ActionResult> Payments(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await portal.PaymentsAsync(c, loanId, ct)) : NotFound();

    [HttpGet("loans/{loanId:int}/debit-order")]
    public async Task<ActionResult> DebitOrder(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.DebitOrderAsync(c, loanId, ct)) : NotFound();

    // ---- Documents ----

    [HttpGet("documents")]
    public async Task<ActionResult> Documents(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? Ok(new { formatNote = PortalService.FormatNote, items = await portal.DocumentsAsync(c, ct) }) : NotFound();

    [HttpGet("documents/{key}/download")]
    public async Task<ActionResult> Download(string key, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await portal.DownloadAsync(c, key, ct);
        return result.Ok ? File(result.Value!.Content, result.Value.ContentType, result.Value.FileName) : Problem(statusCode: result.Status, detail: result.Error);
    }

    // ---- Requests ----

    [HttpGet("requests")]
    public async Task<ActionResult> Requests(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? Ok(await requests.RequestsAsync(c, ct)) : NotFound();

    [HttpGet("requests/options")]
    public ActionResult Options() => Ok(new
    {
        complaintCategories = PortalRequestRules.ComplaintCategories,
        restructureSubjects = PortalRequestRules.RestructureSubjects.Select(s => s.ToString()),
        formatNote = PortalService.FormatNote
    });

    [HttpPost("requests/balance")]
    public async Task<ActionResult> Balance(PortalBalanceRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.BalanceAsync(c, r.LoanId, r.From, r.To, ct)) : NotFound();

    [HttpPost("requests/settlement")]
    public async Task<ActionResult> Settlement(PortalSettlementRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.SettlementAsync(c, r.LoanId, r.Date, ct)) : NotFound();

    [HttpPost("requests/dispute")]
    public async Task<ActionResult> Dispute(PortalDisputeRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.DisputeAsync(c, r.LoanId, r.Reasons, r.EntryIds, r.DisputedAmount, ct)) : NotFound();

    [HttpPost("requests/reasons")]
    public async Task<ActionResult> Reasons(PortalReasonsRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.ReasonsAsync(c, r.ApplicationId, ct)) : NotFound();

    [HttpPost("requests/copy")]
    public async Task<ActionResult> Copy(PortalCopyRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.CopyAsync(c, r.DocumentKey, ct)) : NotFound();

    [HttpPost("requests/preference")]
    public async Task<ActionResult> Preference(PortalPreferenceRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c
            ? FromResult(await requests.PreferenceAsync(c, UserId, new PreferenceInput(r.Kind, r.Value, r.Line1, r.Line2, r.City, r.PostalCode, r.Location, r.StepUpToken), ct))
            : NotFound();

    [HttpGet("marketing")]
    public async Task<ActionResult> MarketingChoices(CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var p = await marketing.CurrentAsync(c, ct);
        return Ok(new { optOutTelemarketing = p?.OptOutTelemarketing ?? false, optOutListSharing = p?.OptOutListSharing ?? false, optOutMassMessages = p?.OptOutMassMessages ?? false, declineLimitIncreases = p?.DeclineLimitIncreases ?? false, chosenAt = p?.ChosenAt });
    }

    [HttpPost("requests/marketing")]
    public async Task<ActionResult> Marketing(PortalMarketingRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.MarketingAsync(c, r.OptOutTelemarketing, r.OptOutListSharing, r.OptOutMassMessages, r.DeclineLimitIncreases, ct)) : NotFound();

    [HttpPost("requests/debit-order/cancel")]
    public async Task<ActionResult> CancelDebitOrder(PortalCancelDebitOrderRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.CancelDebitOrderAsync(c, r.LoanId, r.Reason, ct)) : NotFound();

    [HttpPost("requests/debit-order/change")]
    public async Task<ActionResult> ChangeDebitOrder(PortalChangeDebitOrderRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.ChangeDebitOrderAsync(c, UserId, r.LoanId, r.Agreed, r.WordingVersion, r.StepUpToken, ct)) : NotFound();

    [HttpPost("requests/debt-review")]
    public async Task<ActionResult> DebtReview(PortalDebtReviewRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.DebtReviewAsync(c, r.CounsellorName, r.CounsellorContact, r.AppliedOn, ct)) : NotFound();

    [HttpPost("requests/complaint")]
    public async Task<ActionResult> Complaint(PortalComplaintRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.ComplaintAsync(c, r.LoanId, r.Category, r.Description, ct)) : NotFound();

    [HttpPost("requests/information")]
    public async Task<ActionResult> Information(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.InformationAsync(c, ct)) : NotFound();

    [HttpPost("requests/restructure")]
    public async Task<ActionResult> Restructure(PortalRestructureRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await requests.RestructureAsync(c, r.LoanId, r.Subject, r.Description, ct)) : NotFound();

    // ---- Inbox ----

    [HttpGet("inbox")]
    public async Task<ActionResult> Inbox([FromQuery] bool unreadOnly, [FromQuery] InboxKind? kind, [FromQuery] int skip = 0, [FromQuery] int take = 50, CancellationToken ct = default) =>
        await CustomerAsync(ct) is { } c ? Ok(await inbox.ListAsync(c, unreadOnly, kind, skip, take, ct)) : NotFound();

    [HttpGet("inbox/unread-count")]
    public async Task<ActionResult> Unread(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? Ok(new { unread = await inbox.UnreadCountAsync(c, ct) }) : NotFound();

    [HttpGet("inbox/{id:int}")]
    public async Task<ActionResult> Open(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await inbox.OpenAsync(c, id, ct)) : NotFound();

    [HttpPost("inbox/{id:int}/read")]
    public async Task<ActionResult> MarkRead(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await inbox.MarkAsync(c, id, true, ct)) : NotFound();

    [HttpPost("inbox/{id:int}/unread")]
    public async Task<ActionResult> MarkUnread(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await inbox.MarkAsync(c, id, false, ct)) : NotFound();

    [HttpPost("inbox/read-all")]
    public async Task<ActionResult> ReadAll(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? Ok(new { marked = await inbox.MarkAllReadAsync(c, ct) }) : NotFound();
}
