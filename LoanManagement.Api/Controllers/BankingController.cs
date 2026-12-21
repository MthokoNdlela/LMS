using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LoanManagement.Api.Controllers;

public record BankDetailsRequest(
    [StringLength(100)] string? BankName, [StringLength(10)] string? BranchCode, [StringLength(40)] string? AccountNumber, BankAccountType AccountType,
    [StringLength(200)] string? HolderName, [StringLength(100)] string? StepUpToken);
public record DebitOrderConsentRequest(bool Agreed, [StringLength(30)] string? WordingVersion, [StringLength(100)] string? StepUpToken);

// Requirement 10.8: the consumer's own bank account, debit order authority and payout status. A thin layer over the
// services. An applicant reaches only their own account and loans.
[Route("api/banking")]
[Authorize(Roles = Roles.Applicant)]
public class BankingController(BankAccountService accounts, DebitOrderAuthorityService authority, PayoutService payouts, IAccess access) : ApiControllerBase
{
    private async Task<int?> CustomerAsync(CancellationToken ct) => await access.CustomerIdAsync(ct);

    [HttpGet("bank-account")]
    public async Task<ActionResult> Account(CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await accounts.ScreenAsync(c, ct)) : NotFound();

    [HttpPut("bank-account")]
    [EnableRateLimiting("submit")]
    public async Task<ActionResult> SaveAccount(BankDetailsRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c
            ? FromResult(await accounts.SubmitAsync(c, access.UserId, new BankDetailsInput(r.BankName, r.BranchCode, r.AccountNumber, r.AccountType, r.HolderName, r.StepUpToken), ct))
            : NotFound();

    [HttpGet("loans/{loanId:int}/debit-order")]
    public async Task<ActionResult> DebitOrder(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await authority.ScreenAsync(c, loanId, ct)) : NotFound();

    [HttpPost("loans/{loanId:int}/debit-order")]
    public async Task<ActionResult> Agree(int loanId, DebitOrderConsentRequest r, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await authority.AgreeAsync(c, access.UserId, loanId, r.Agreed, r.WordingVersion, r.StepUpToken, ct)) : NotFound();

    [HttpPost("loans/{loanId:int}/online-payment-choice")]
    public async Task<ActionResult> ChooseOnlinePayment(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await authority.ChooseOnlinePaymentAsync(c, loanId, ct)) : NotFound();

    [HttpGet("loans/{loanId:int}/payout")]
    public async Task<ActionResult> Payout(int loanId, CancellationToken ct) =>
        await CustomerAsync(ct) is { } c ? FromResult(await payouts.ConsumerStatusAsync(c, loanId, ct)) : NotFound();
}

// Staff list the payouts, see why one failed and try it again. Paying a loan out is never started from the browser.
[Route("api/payouts")]
[Authorize(Roles = Roles.Staff)]
public class PayoutsController(PayoutService payouts) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult> List([FromQuery] PayoutStatus? status, CancellationToken ct) => Ok(await payouts.ListAsync(status, ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult> Get(int id, CancellationToken ct) => FromResult(await payouts.GetAsync(id, ct));

    [Authorize(Roles = Roles.FinanceTeam)]
    [HttpPost("{id:int}/retry")]
    public async Task<ActionResult> Retry(int id, CancellationToken ct)
    {
        var result = await payouts.RetryAsync(id, ct);
        return result.Ok ? FromResult(await payouts.GetAsync(id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }

    // Starts the payout for a loan whose steps are all done (for example one that was made in a branch).
    [Authorize(Roles = Roles.FinanceTeam)]
    [HttpPost("loans/{loanId:int}")]
    public async Task<ActionResult> Run(int loanId, CancellationToken ct)
    {
        var result = await payouts.CreateAsync(loanId, ct);
        return result.Ok ? FromResult(await payouts.GetAsync(result.Value!.Id, ct)) : Problem(statusCode: result.Status, detail: result.Error);
    }
}
