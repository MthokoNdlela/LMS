using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LoanManagement.Api.Controllers;

public record StartApplicationRequest([Range(0.01, 1_000_000_000)] decimal Amount, [Range(1, 600)] int TermMonths, [StringLength(500)] string? Purpose);
public record PersonalRequest(EmploymentStatus Employment, [StringLength(200)] string? EmployerName, [StringLength(200)] string? AddressLine1, [StringLength(200)] string? AddressLine2, [StringLength(100)] string? City, [StringLength(10)] string? PostalCode);
public record FinancesRequest(
    IncomeType IncomeType, decimal GrossMonthlyIncome, decimal[]? PayPeriodIncomes, decimal StatutoryDeductions, decimal DeclaredExpenses,
    decimal? DeclaredObligations, bool HouseholdShared, bool BusinessPurpose, decimal? BusinessRevenueEstimate, [StringLength(1000)] string? BusinessBasis);
public record DeclarationsRequest(bool? Adult, bool? CourtOrder, bool? DebtReview, bool TruthConfirmed);
public record SubmitRequest([StringLength(64)] string? IdempotencyKey);
public record InsuranceRequest(
    InsuranceChoiceKind? Choice, Services.Nca.InsuranceCover? Cover, [StringLength(200)] string? OwnInsurer, [StringLength(100)] string? OwnPolicyNumber,
    decimal? OwnCoverAmount, decimal? OwnMonthlyPremium, bool OwnBenefitsConfirmed);
public record JourneyMarketingRequest(bool Telemarketing, bool ListSharing, bool MassMessages, bool LimitIncreases);
public record SectionsViewedRequest(int SectionsViewed);
public record WaiverRequest([Required, StringLength(500)] string Reason);

public class UploadDocumentRequest
{
    [Required] public DocumentType? Type { get; set; }
    [Required] public IFormFile? File { get; set; }
}

// Requirements 10.3 to 10.7: the consumer's journey from application to signed agreement. A thin layer: every rule is
// enforced by the services, and an applicant can only reach their own application.
[Route("api/journey")]
[Authorize(Roles = Roles.Applicant)]
public class JourneyController(
    JourneyService journey, WebContractingService web, DocumentUploadService uploads, IAccess access, IChannelContext channels) : ApiControllerBase
{
    private JourneyContext Context => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString(), channels.Channel);

    private async Task<int?> CustomerAsync(CancellationToken ct) => await access.CustomerIdAsync(ct);

    private ActionResult NoProfile() => Problem(statusCode: StatusCodes.Status409Conflict, detail: "Create your profile before applying for a loan.");

    [HttpGet("config")]
    public async Task<ActionResult> Config(CancellationToken ct) => Ok(await journey.ConfigAsync(ct));

    [HttpGet("cost")]
    public async Task<ActionResult> Cost([FromQuery] decimal amount, [FromQuery] int termMonths, CancellationToken ct) =>
        await CustomerAsync(ct) is { } id ? FromResult(await journey.CostAsync(id, amount, termMonths, ct)) : NoProfile();

    [HttpGet("applications/current")]
    public async Task<ActionResult> Current(CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } id) return NoContent();
        var draft = await journey.CurrentDraftAsync(id, ct);
        return draft is null ? NoContent() : Ok(await journey.BuildDraftViewAsync(draft, ct));
    }

    [EnableRateLimiting("submit")]
    [HttpPost("applications")]
    public async Task<ActionResult> Start(StartApplicationRequest r, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } id) return NoProfile();
        var result = await journey.StartAsync(id, r.Amount, r.TermMonths, r.Purpose, Context, ct);
        return result.Ok ? FromResult(await journey.DraftViewAsync(id, result.Value!.Id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [HttpGet("applications/{id:int}/draft")]
    public async Task<ActionResult> Draft(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await journey.DraftViewAsync(c, id, ct)) : NotFound();

    [HttpPut("applications/{id:int}/steps/amount")]
    public async Task<ActionResult> SaveAmount(int id, StartApplicationRequest r, CancellationToken ct) =>
        await Saved(id, (c) => journey.SaveAmountAsync(c, id, r.Amount, r.TermMonths, r.Purpose, Context, ct), ct);

    [HttpPut("applications/{id:int}/steps/personal")]
    public async Task<ActionResult> SavePersonal(int id, PersonalRequest r, CancellationToken ct) =>
        await Saved(id, (c) => journey.SavePersonalAsync(c, id, new PersonalInput(r.Employment, r.EmployerName, r.AddressLine1, r.AddressLine2, r.City, r.PostalCode), ct), ct);

    [HttpPut("applications/{id:int}/steps/finances")]
    public async Task<ActionResult> SaveFinances(int id, FinancesRequest r, CancellationToken ct) =>
        await Saved(id, (c) => journey.SaveFinancesAsync(c, id, new FinancesInput(r.IncomeType, r.GrossMonthlyIncome, r.PayPeriodIncomes, r.StatutoryDeductions,
            r.DeclaredExpenses, r.DeclaredObligations, r.HouseholdShared, r.BusinessPurpose, r.BusinessRevenueEstimate, r.BusinessBasis), ct), ct);

    [HttpPut("applications/{id:int}/steps/declarations")]
    public async Task<ActionResult> SaveDeclarations(int id, DeclarationsRequest r, CancellationToken ct) =>
        await Saved(id, (c) => journey.SaveDeclarationsAsync(c, id, new DeclarationsInput(r.Adult, r.CourtOrder, r.DebtReview, r.TruthConfirmed), ct), ct);

    private async Task<ActionResult> Saved(int id, Func<int, Task<ServiceResult<LoanApplication>>> save, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await save(c);
        return result.Ok ? FromResult(await journey.DraftViewAsync(c, id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [EnableRateLimiting("submit")]
    [HttpPost("applications/{id:int}/documents")]
    [RequestSizeLimit(UploadedFilesLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadedFilesLimit)]
    public async Task<ActionResult> Upload(int id, [FromForm] UploadDocumentRequest form, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        if (!(await journey.DraftViewAsync(c, id, ct)).Ok) return NotFound();

        await using var stream = new MemoryStream();
        await form.File!.CopyToAsync(stream, ct);
        var result = await uploads.UploadAsync(c, id, form.Type!.Value, form.File.FileName, form.File.ContentType, stream.ToArray(), ct);
        return result.Ok ? Ok(Dtos.DocumentResponse.From(result.Value!)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    private const long UploadedFilesLimit = Services.Nca.UploadedFiles.MaxBytes + 500_000;

    [EnableRateLimiting("submit")]
    [HttpPost("applications/{id:int}/submit")]
    public async Task<ActionResult> Submit(int id, SubmitRequest r, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await journey.SubmitAsync(c, id, r.IdempotencyKey, Context, ct);
        return result.Ok ? FromResult(await journey.StatusAsync(c, id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [HttpGet("applications/{id:int}/status")]
    public async Task<ActionResult> Status(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await journey.StatusAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/outcome-views")]
    public async Task<ActionResult> OutcomeViewed(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await journey.RecordOutcomeViewAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/withdraw")]
    public async Task<ActionResult> Withdraw(int id, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await journey.WithdrawAsync(c, id, ct);
        return result.Ok ? FromResult(await journey.StatusAsync(c, id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [HttpPost("applications/{id:int}/reasons")]
    public async Task<ActionResult> AskForReasons(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await journey.RequestReasonsAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/offer/{decision}")]
    public async Task<ActionResult> AnswerOffer(int id, string decision, CancellationToken ct)
    {
        if (decision is not ("accept" or "decline")) return NotFound();
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await journey.RespondToOfferAsync(c, id, decision == "accept", ct);
        return result.Ok ? FromResult(await journey.StatusAsync(c, id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    // ---- Quotation ----

    [HttpGet("applications/{id:int}/quotation")]
    public async Task<ActionResult> Quotation(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.QuotationAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/quotation/request")]
    public async Task<ActionResult> RequestQuotation(int id, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await web.RequestQuotationAsync(c, id, ct);
        return result.Ok ? FromResult(await web.QuotationAsync(c, id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [HttpPost("applications/{id:int}/quotation/opened")]
    public async Task<ActionResult> QuotationOpened(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.MarkQuotationOpenedAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/quotation/viewed")]
    public async Task<ActionResult> QuotationViewed(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.MarkQuotationViewedAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/quotation/accept")]
    public async Task<ActionResult> AcceptQuotation(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.AcceptQuotationAsync(c, id, ct)) : NotFound();

    [HttpGet("applications/{id:int}/quotation/download")]
    public async Task<ActionResult> DownloadQuotation(int id, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await web.QuotationDownloadAsync(c, id, ct);
        return result.Ok ? File(System.Text.Encoding.UTF8.GetBytes(result.Value.Html), "text/html; charset=utf-8", result.Value.FileName) : Problem(statusCode: result.Status, detail: result.Error);
    }

    // ---- The three screens before the agreement ----

    [HttpGet("applications/{id:int}/insurance")]
    public async Task<ActionResult> Insurance(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.InsuranceScreenAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/insurance")]
    public async Task<ActionResult> ChooseInsurance(int id, InsuranceRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c
            ? FromResult(await web.ChooseInsuranceAsync(c, id, new InsuranceInput(r.Choice, r.Cover, r.OwnInsurer, r.OwnPolicyNumber, r.OwnCoverAmount, r.OwnMonthlyPremium, r.OwnBenefitsConfirmed), ct))
            : NotFound();

    [HttpGet("applications/{id:int}/marketing")]
    public async Task<ActionResult> Marketing(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.MarketingScreenAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/marketing")]
    public async Task<ActionResult> SaveMarketing(int id, JourneyMarketingRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.SaveMarketingAsync(c, id, r.Telemarketing, r.ListSharing, r.MassMessages, r.LimitIncreases, ct)) : NotFound();

    // ---- Agreement ----

    [HttpGet("applications/{id:int}/agreement")]
    public async Task<ActionResult> Agreement(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.AgreementScreenAsync(c, id, ct)) : NotFound();

    [HttpPost("applications/{id:int}/agreement/viewed")]
    public async Task<ActionResult> AgreementViewed(int id, SectionsViewedRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await web.MarkAgreementViewedAsync(c, id, r.SectionsViewed, ct)) : NotFound();

    [HttpGet("applications/{id:int}/agreement/download")]
    public async Task<ActionResult> DownloadAgreement(int id, CancellationToken ct)
    {
        if (await CustomerAsync(ct) is not { } c) return NotFound();
        var result = await web.AgreementDownloadAsync(c, id, ct);
        return result.Ok ? File(System.Text.Encoding.UTF8.GetBytes(result.Value.Html), "text/html; charset=utf-8", result.Value.FileName) : Problem(statusCode: result.Status, detail: result.Error);
    }
}

// Staff side of the journey: the waiting-period exception and the understanding checks that need a conversation.
[Route("api/journey-staff")]
public class JourneyStaffController(JourneyService journey, WebContractingService web) : ApiControllerBase
{
    [Authorize(Roles = Roles.Credit)]
    [HttpPost("customers/{customerId:int}/reapply-waiver")]
    public async Task<ActionResult> Waive(int customerId, WaiverRequest r, CancellationToken ct) =>
        FromResult(await journey.WaiveReapplicationAsync(customerId, r.Reason, ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("understanding-queue")]
    public async Task<ActionResult> UnderstandingQueue(CancellationToken ct) => Ok(await web.UnderstandingQueueAsync(ct));
}
