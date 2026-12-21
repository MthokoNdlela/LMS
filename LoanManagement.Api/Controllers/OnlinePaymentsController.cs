using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace LoanManagement.Api.Controllers;

public record PreviewPaymentRequest([Range(0.01, 1_000_000_000)] decimal Amount);
public record StartPaymentRequest(
    [Range(0.01, 1_000_000_000)] decimal Amount, OnlinePaymentMethod Method, [StringLength(64)] string? IdempotencyKey, [StringLength(20)] string? TestOutcome);
public record SettlementStatementRequest(DateOnly Date);
public record SettleRequest(OnlinePaymentMethod Method, int? StatementId, [StringLength(64)] string? IdempotencyKey, [StringLength(20)] string? TestOutcome);

// Requirement 10.10: the consumer pays, settles and sees their payments. A thin layer: the rules (any amount, the
// allocation order, no added fee) are in the services, and an applicant reaches only their own loans.
[Route("api/pay")]
public class OnlinePaymentsController(OnlinePaymentService online, IAccess access, IOptions<PaymentGatewayOptions> gatewayOptions) : ApiControllerBase
{
    private async Task<int?> CustomerAsync(CancellationToken ct) => await access.CustomerIdAsync(ct);

    [Authorize(Roles = Roles.Applicant)]
    [HttpGet("loans/{loanId:int}/options")]
    public async Task<ActionResult> Options(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.OptionsAsync(c, loanId, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [HttpPost("loans/{loanId:int}/preview")]
    public async Task<ActionResult> Preview(int loanId, PreviewPaymentRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.PreviewAsync(c, loanId, r.Amount, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [EnableRateLimiting("submit")]
    [HttpPost("loans/{loanId:int}/payments")]
    public async Task<ActionResult> Start(int loanId, StartPaymentRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.StartAsync(c, loanId, r.Amount, r.Method, r.IdempotencyKey, r.TestOutcome, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [HttpGet("loans/{loanId:int}/payments")]
    public async Task<ActionResult> History(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.HistoryAsync(c, loanId, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [HttpGet("payments/{id:int}")]
    public async Task<ActionResult> Get(int id, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.GetAsync(c, id, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [HttpGet("loans/{loanId:int}/settlement")]
    public async Task<ActionResult> Settlement(int loanId, [FromQuery] DateOnly? date, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.SettlementAsync(c, loanId, date ?? Today, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [HttpPost("loans/{loanId:int}/settlement-statement")]
    public async Task<ActionResult> Statement(int loanId, SettlementStatementRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.RequestStatementAsync(c, loanId, r.Date, ct)) : NotFound();

    [Authorize(Roles = Roles.Applicant)]
    [EnableRateLimiting("submit")]
    [HttpPost("loans/{loanId:int}/settle")]
    public async Task<ActionResult> Settle(int loanId, SettleRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await online.PaySettlementAsync(c, loanId, r.Method, r.StatementId, r.IdempotencyKey, r.TestOutcome, ct)) : NotFound();

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("online")]
    public async Task<ActionResult> ForStaff([FromQuery] OnlinePaymentStatus? status, CancellationToken ct) => Ok(await online.ListForStaffAsync(status, ct));

    // The payment provider tells us the result of a payment (for example a payment that was pending, or one that was
    // returned later). The message is accepted only when its signature, made with the shared secret, is right.
    [AllowAnonymous]
    [EnableRateLimiting("public")]
    [RequestSizeLimit(20_000)]
    [HttpPost("gateway-callback")]
    public async Task<ActionResult> Callback(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);
        if (!GatewaySignature.IsValid(gatewayOptions.Value.GatewayCallbackSecret, body, Request.Headers["X-Signature"].ToString()))
            return Problem(statusCode: StatusCodes.Status401Unauthorized, detail: "The signature is not valid.");

        GatewayCallback? callback;
        try { callback = JsonSerializer.Deserialize<GatewayCallback>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return Invalid("body", "The message is not valid."); }
        if (callback is null) return Invalid("body", "The message is empty.");

        var result = await online.HandleCallbackAsync(callback, ct);
        return result.Ok ? Ok(new { status = result.Value!.Status.ToString() }) : Problem(statusCode: result.Status, detail: result.Error);
    }
}
