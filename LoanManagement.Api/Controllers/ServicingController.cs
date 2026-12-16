using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

public record StatementRequest(DateOnly PeriodStart, DateOnly PeriodEnd);
public record RunDueRequest(DateOnly? AsOf);
public record IntervalRequest(int Months, DateOnly? AgreedOn);
public record BalanceRequestBody(RequestChannel Channel, DateOnly? From, DateOnly? To, bool Oral, string? CallNote, bool StaffOverride, string? Note);
public record AuthorisationRequest(string BankName, string AccountHolder, string AccountNumber, decimal MaxAmount, bool FormulaIsAmountDue, string? PermittedDays, string ConsentEvidence);
public record WritingRequest(DateOnly On);
public record CancelAuthorisationRequest(bool ByConsumer, string Reason);
public record BankFileRequest(DateOnly Date);
public record DisputeRequest(RequestChannel Channel, string Reasons, List<long>? EntryIds, decimal DisputedAmount, DateOnly? ReceivedOn);
public record DisputeAnswerRequest(bool EntryWasWrong, string Response, string? Outcome);
public record DisputeEscalateRequest(DisputeStatus To, string Reference);
public record ChangeBody(ChangeSubject Subject, string Description, decimal? OldValue, decimal? NewValue, bool AgreedByConsumer, bool VariableRate);
public record AdverseBody(AdverseActionType Action, string Description, string? TargetStatus);
public record DecisionBody(bool Approve, string Reason);

// Module 6: the account after the agreement is signed. Consumers see their own loans; staff see all.
[Route("api")]
public class ServicingController(
    AppDbContext db, IAccess access, StatementService statements, DisputeService disputes, ChangeService changes, DebitOrderService debit,
    RightsService rights, IPaymentService payments, LedgerService ledger) : ApiControllerBase
{
    private async Task<bool> CanSeeLoanAsync(int loanId, CancellationToken ct)
    {
        var customerId = await db.Loans.AsNoTracking().Where(l => l.Id == loanId).Select(l => (int?)l.CustomerId).FirstOrDefaultAsync(ct);
        return customerId is not null && await access.CanAccessCustomerAsync(customerId.Value, ct);
    }

    // ---- Ledger and statements ----

    [HttpGet("loans/{loanId:int}/ledger")]
    public async Task<ActionResult> Ledger(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        var entries = await ledger.EntriesAsync(loanId, ct);
        return Ok(new
        {
            balanceCents = LedgerService.Balance(entries),
            firstBrokenEntry = LedgerService.FirstBrokenEntry(entries),
            entries = entries.Select(e => new { e.Id, e.Type, e.Component, e.Direction, e.AmountCents, e.ValueDate, e.PostingDate, e.Reference, e.ReversesEntryId, e.Hash })
        });
    }

    [HttpGet("loans/{loanId:int}/statements")]
    public async Task<ActionResult> Statements(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        return Ok(await db.Statements.AsNoTracking().Where(s => s.LoanId == loanId).OrderByDescending(s => s.PeriodEnd)
            .Select(s => new { s.Id, s.StatementNumber, s.PeriodStart, s.PeriodEnd, s.OpeningCents, s.ClosingCents, s.ArrearsAmount, s.IsDuplicate, s.DeliveredAt, s.DeliveredVia }).ToListAsync(ct));
    }

    [HttpGet("statements/{id:int}")]
    public async Task<ActionResult> Statement(int id, CancellationToken ct)
    {
        var s = await db.Statements.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null || !await CanSeeLoanAsync(s.LoanId, ct)) return NotFound();
        return Ok(s);
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("loans/{loanId:int}/statements")]
    public async Task<ActionResult> Generate(int loanId, StatementRequest r, CancellationToken ct) =>
        FromResult(await statements.GenerateAsync(loanId, r.PeriodStart, r.PeriodEnd, false, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("statements/run-due")]
    public async Task<ActionResult> RunDue(RunDueRequest r, CancellationToken ct)
    {
        var (issued, skipped, problems) = await statements.RunDueAsync(r.AsOf ?? Today, ct);
        return Ok(new { issued, skipped, problems });
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("statements/{id:int}/duplicate")]
    public async Task<ActionResult> Duplicate(int id, CancellationToken ct) => FromResult(await statements.DuplicateAsync(id, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPut("loans/{loanId:int}/statement-interval")]
    public async Task<ActionResult> Interval(int loanId, IntervalRequest r, CancellationToken ct)
    {
        var result = await statements.SetIntervalAsync(loanId, r.Months, r.AgreedOn, ct);
        return result.Ok ? Ok(new { result.Value!.StatementIntervalMonths, result.Value.StatementFrequencyAgreedOn }) : Problem(statusCode: result.Status, detail: result.Error);
    }

    // ---- Balance statements ----

    [HttpGet("loans/{loanId:int}/balance-requests")]
    public async Task<ActionResult> BalanceRequests(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        return Ok(await db.BalanceRequests.AsNoTracking().Where(r => r.LoanId == loanId).OrderByDescending(r => r.RequestedAt).ToListAsync(ct));
    }

    [HttpPost("loans/{loanId:int}/balance-requests")]
    public async Task<ActionResult> RequestBalance(int loanId, BalanceRequestBody b, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        var staff = access.IsStaff;
        return FromResult(await statements.RequestBalanceAsync(loanId, b.Channel, b.From, b.To, b.Oral && staff, b.CallNote, b.StaffOverride && staff, b.Note, ct));
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("balance-requests/{id:int}/deliver")]
    public async Task<ActionResult> DeliverBalance(int id, CancellationToken ct) => FromResult(await statements.DeliverBalanceAsync(id, ct));

    // ---- Settlement ----

    [HttpGet("loans/{loanId:int}/settlement-quotes")]
    public async Task<ActionResult> Quotes(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        return Ok(await db.SettlementQuotes.AsNoTracking().Where(q => q.LoanId == loanId).OrderByDescending(q => q.RequestedAt).ToListAsync(ct));
    }

    [HttpPost("loans/{loanId:int}/settlement-quotes")]
    public async Task<ActionResult> Quote(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        return FromResult(await statements.QuoteSettlementAsync(loanId, ct));
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("settlement-quotes/{id:int}/deliver")]
    public async Task<ActionResult> DeliverQuote(int id, CancellationToken ct) => FromResult(await statements.DeliverQuoteAsync(id, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("settlement-quotes/{id:int}/pay")]
    public async Task<ActionResult> PayQuote(int id, CancellationToken ct) => FromResult(await statements.PayQuoteAsync(id, payments, ct));

    [HttpGet("loans/{loanId:int}/paid-up-letter")]
    public async Task<ActionResult> PaidUp(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        var r = await statements.PaidUpLetterAsync(loanId, ct);
        return r.Ok ? Ok(new { text = r.Value }) : Problem(statusCode: r.Status, detail: r.Error);
    }

    // ---- Debit orders ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("loans/{loanId:int}/payment-authorisations")]
    public async Task<ActionResult> Authorisations(int loanId, CancellationToken ct) =>
        Ok(await db.PaymentAuthorisations.AsNoTracking().Where(a => a.LoanId == loanId).OrderByDescending(a => a.CreatedAt)
            .Select(a => new { a.Id, a.BankName, a.AccountHolder, a.AccountMasked, a.MaxAmount, a.FormulaIsAmountDue, a.PermittedDays, a.ReducedToWritingOn, a.Form27SentAt, a.Status, a.EndedAt, a.EndedReason }).ToListAsync(ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("loans/{loanId:int}/payment-authorisations")]
    public async Task<ActionResult> Authorise(int loanId, AuthorisationRequest r, CancellationToken ct)
    {
        var result = await debit.CreateAsync(loanId, r.BankName, r.AccountHolder, r.AccountNumber, r.MaxAmount, r.FormulaIsAmountDue, r.PermittedDays ?? "", r.ConsentEvidence, ct);
        return result.Ok ? Ok(new { result.Value!.Id, result.Value.AccountMasked, result.Value.Status }) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("payment-authorisations/{id:int}/writing")]
    public async Task<ActionResult> Writing(int id, WritingRequest r, CancellationToken ct) => Slim(await debit.ReduceToWritingAsync(id, r.On, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("payment-authorisations/{id:int}/form27")]
    public async Task<ActionResult> Form27(int id, CancellationToken ct) => Slim(await debit.SendForm27Async(id, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("payment-authorisations/{id:int}/cancel")]
    public async Task<ActionResult> CancelAuth(int id, CancelAuthorisationRequest r, CancellationToken ct) => Slim(await debit.CancelAsync(id, r.ByConsumer, r.Reason, ct));

    private ActionResult Slim(Services.ServiceResult<PaymentAuthorisation> r) =>
        r.Ok ? Ok(new { r.Value!.Id, r.Value.AccountMasked, r.Value.Status, r.Value.Form27SentAt, r.Value.ReducedToWritingOn }) : Problem(statusCode: r.Status, detail: r.Error);

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("collections/bank-file")]
    public async Task<ActionResult> BankFile(BankFileRequest r, CancellationToken ct) => Ok(await debit.BuildFileAsync(r.Date, ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("collections/items")]
    public async Task<ActionResult> Items([FromQuery] DateOnly? date, CancellationToken ct) =>
        Ok(await db.CollectionItems.AsNoTracking().Where(c => date == null || c.CollectionDate == date).OrderByDescending(c => c.CollectionDate).ThenBy(c => c.Id).Take(200)
            .Select(c => new { c.Id, c.CollectionDate, c.LoanId, c.Amount, c.Allowed, c.BlockedReason, c.FileName }).ToListAsync(ct));

    // ---- Disputes ----

    [HttpGet("loans/{loanId:int}/disputes")]
    public async Task<ActionResult> LoanDisputes(int loanId, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        return Ok(await db.Disputes.AsNoTracking().Where(d => d.LoanId == loanId).OrderByDescending(d => d.ReceivedOn).ToListAsync(ct));
    }

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("disputes")]
    public async Task<ActionResult> AllDisputes([FromQuery] bool openOnly = true, CancellationToken ct = default) =>
        Ok(await db.Disputes.AsNoTracking().Where(d => !openOnly || d.Status != DisputeStatus.Closed).OrderBy(d => d.ResponseDue).Take(200).ToListAsync(ct));

    [HttpPost("loans/{loanId:int}/disputes")]
    public async Task<ActionResult> OpenDispute(int loanId, DisputeRequest r, CancellationToken ct)
    {
        if (!await CanSeeLoanAsync(loanId, ct)) return NotFound();
        return FromResult(await disputes.OpenAsync(loanId, r.Channel, r.Reasons, r.EntryIds, r.DisputedAmount, access.IsStaff ? r.ReceivedOn : null, ct));
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("disputes/{id:int}/answer")]
    public async Task<ActionResult> Answer(int id, DisputeAnswerRequest r, CancellationToken ct) => FromResult(await disputes.AnswerAsync(id, r.EntryWasWrong, r.Response, r.Outcome, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("disputes/{id:int}/escalate")]
    public async Task<ActionResult> Escalate(int id, DisputeEscalateRequest r, CancellationToken ct) => FromResult(await disputes.EscalateAsync(id, r.To, r.Reference, ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("disputes/{id:int}/close")]
    public async Task<ActionResult> CloseDispute(int id, CancellationToken ct) => FromResult(await disputes.CloseAsync(id, ct));

    // ---- Changes to the agreement ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("loans/{loanId:int}/changes")]
    public async Task<ActionResult> Changes(int loanId, CancellationToken ct) =>
        Ok(await db.ChangeRequests.AsNoTracking().Where(c => c.LoanId == loanId).OrderByDescending(c => c.RequestedAt).ToListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("loans/{loanId:int}/term-versions")]
    public async Task<ActionResult> Versions(int loanId, CancellationToken ct) =>
        Ok(await db.LoanTermVersions.AsNoTracking().Where(v => v.LoanId == loanId).OrderBy(v => v.Version)
            .Select(v => new { v.Version, v.EffectiveFrom, v.Source, v.MonthlyRatePercent, v.MonthlyServiceFee, v.TermMonths }).ToListAsync(ct));

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("loans/{loanId:int}/changes")]
    public async Task<ActionResult> RequestChange(int loanId, ChangeBody b, CancellationToken ct)
    {
        var r = await changes.RequestAsync(loanId, b.Subject, b.Description, b.OldValue, b.NewValue, b.AgreedByConsumer, b.VariableRate, ct);
        return r.Value is not null ? StatusCode(r.Ok ? 200 : 409, new { change = r.Value, error = r.Error }) : Problem(statusCode: r.Status, detail: r.Error);
    }

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("changes/{id:int}/notice")]
    public async Task<ActionResult> ChangeNotice(int id, CancellationToken ct) => FromResult(await changes.DeliverNoticeAsync(id, ct));

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("changes/{id:int}/sign")]
    public async Task<ActionResult> SignChange(int id, CancellationToken ct) => FromResult(await changes.SignAsync(id, ct));

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("changes/{id:int}/apply")]
    public async Task<ActionResult> ApplyChange(int id, CancellationToken ct) => FromResult(await changes.ApplyAsync(id, ct));

    // ---- Rights exercised and adverse actions ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("rights-flags")]
    public async Task<ActionResult> Flags([FromQuery] int? customerId, CancellationToken ct) =>
        Ok(await db.RightsFlags.AsNoTracking().Where(f => customerId == null || f.CustomerId == customerId).OrderByDescending(f => f.SetOn).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("adverse-actions")]
    public async Task<ActionResult> Adverse([FromQuery] AdverseActionStatus? status, CancellationToken ct) =>
        Ok(await db.AdverseActionRequests.AsNoTracking().Where(a => status == null || a.Status == status).OrderByDescending(a => a.RequestedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Collections)]
    [HttpPost("loans/{loanId:int}/adverse-actions")]
    public async Task<ActionResult> RequestAdverse(int loanId, AdverseBody b, CancellationToken ct) => FromResult(await rights.RequestAsync(loanId, b.Action, b.Description, b.TargetStatus, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("adverse-actions/{id:int}/decide")]
    public async Task<ActionResult> DecideAdverse(int id, DecisionBody b, CancellationToken ct) => FromResult(await rights.DecideAsync(id, b.Approve, b.Reason, ct));

    // ---- Staff tasks ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("staff-tasks")]
    public async Task<ActionResult> Tasks([FromQuery] bool openOnly = true, CancellationToken ct = default) =>
        Ok(await db.StaffTasks.AsNoTracking().Where(t => !openOnly || !t.Done).OrderBy(t => t.DueOn).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("staff-tasks/{id:int}/done")]
    public async Task<ActionResult> TaskDone(int id, [FromServices] ICurrentUser user, CancellationToken ct)
    {
        var t = await db.StaffTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (t.Done) return ConflictProblem("Already done.");
        t.Done = true;
        t.DoneBy = user.Username;
        t.DoneAt = DateTime.UtcNow;
        db.Audit("StaffTask.Done", t, t.Title);
        await db.SaveChangesAsync(ct);
        return Ok(t);
    }
}
