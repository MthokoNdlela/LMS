using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

public record NoticePreferenceRequest(Section129Delivery Method, string? Location);
public record NoticeDeliveryRequest(string? Tracking, string? PostalConfirmation, string? Recipient, string? Mark, DateOnly DeliveredOn);
public record NoticeResponseRequest(NoticeResponse Response, DateOnly On, bool? PlanKept);
public record EnforcementRequest(EnforcementKind Kind, string? Notes);
public record TransitionRequest(LoanStatus To, string Reason, string? Evidence, bool ComplianceApproved);
public record DebtReviewCaseRequest(DateOnly ApplicationDate, string Counsellor, string? Contact, List<int>? LoanIds);
public record TerminationRequest(DateOnly On);
public record DebtReviewOutcomeRequest(DebtReviewOutcome Outcome, DateOnly On, string? Notes);
public record LegalOrderRequest(
    LegalOrderType Type, DateOnly OrderDate, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string CopyReference, string? Notes,
    int? RestructureMonths, decimal? RestructureRatePercent, decimal? RestructureServiceFee);
public record ApproveRequest(bool Approve);
public record PrescriptionEventRequest(PrescriptionEventType Type, DateOnly Date, string? Note);
public record ReinstatementRequest(decimal PermittedCharges, decimal EnforcementCosts);

// Module 7: default, notices, enforcement, debt review, court orders, loan states and prescription. Staff only.
[Authorize(Roles = Roles.Staff)]
[Route("api")]
public class CollectionsController(AppDbContext db, CollectionsService collections) : ApiControllerBase
{
    [Authorize(Roles = Roles.Collections)]
    [HttpPost("collections/run-daily")]
    public async Task<ActionResult> RunDaily(CancellationToken ct) => Ok(await collections.RunDailyAsync(Today, ct));

    [HttpGet("default-episodes")]
    public async Task<ActionResult> Episodes([FromQuery] bool openOnly = true, CancellationToken ct = default) =>
        Ok(await db.DefaultEpisodes.AsNoTracking().Where(e => !openOnly || e.ClosedOn == null).OrderByDescending(e => e.CalendarDaysInDefault).Take(300).ToListAsync(ct));

    [HttpGet("default-episodes/aging")]
    public async Task<ActionResult> Aging(CancellationToken ct)
    {
        var open = await db.DefaultEpisodes.AsNoTracking().Where(e => e.ClosedOn == null).ToListAsync(ct);
        return Ok(DefaultAging.Buckets.Select(b => new { bucket = b, count = open.Count(e => e.Bucket == b), arrears = open.Where(e => e.Bucket == b).Sum(e => e.ArrearsAmount) }));
    }

    [Authorize(Roles = Roles.Collections)]
    [HttpPut("customers/{customerId:int}/section129-preference")]
    public async Task<ActionResult> Preference(int customerId, NoticePreferenceRequest r, CancellationToken ct)
    {
        var res = await collections.SetNoticePreferenceAsync(customerId, r.Method, r.Location, ct);
        return res.Ok ? Ok(new { res.Value!.Section129Delivery, res.Value.Section129Location, res.Value.Section129PreferenceOn }) : Problem(statusCode: res.Status, detail: res.Error);
    }

    [HttpGet("loans/{loanId:int}/default-notices")]
    public async Task<ActionResult> Notices(int loanId, CancellationToken ct) =>
        Ok(await db.DefaultNotices.AsNoTracking().Where(n => n.LoanId == loanId).OrderByDescending(n => n.CreatedAt).ToListAsync(ct));

    [Authorize(Roles = Roles.Collections)]
    [HttpPost("loans/{loanId:int}/default-notices")]
    public async Task<ActionResult> CreateNotice(int loanId, CancellationToken ct) => FromResult(await collections.CreateNoticeAsync(loanId, ct));

    [Authorize(Roles = Roles.Collections)]
    [HttpPost("default-notices/{id:int}/delivery")]
    public async Task<ActionResult> Delivery(int id, NoticeDeliveryRequest r, CancellationToken ct) =>
        FromResult(await collections.RecordDeliveryAsync(id, r.Tracking, r.PostalConfirmation, r.Recipient, r.Mark, r.DeliveredOn, ct));

    [Authorize(Roles = Roles.Collections)]
    [HttpPost("default-notices/{id:int}/response")]
    public async Task<ActionResult> Response(int id, NoticeResponseRequest r, CancellationToken ct) => FromResult(await collections.RecordResponseAsync(id, r.Response, r.On, r.PlanKept, ct));

    [HttpGet("loans/{loanId:int}/enforcement-eligibility")]
    public async Task<ActionResult> Eligibility(int loanId, CancellationToken ct) => FromResult(await collections.CheckEligibilityAsync(loanId, ct));

    [HttpPost("loans/{loanId:int}/reinstatement")]
    public async Task<ActionResult> Reinstatement(int loanId, ReinstatementRequest r, CancellationToken ct)
    {
        var res = await collections.ReinstatementAsync(loanId, r.PermittedCharges, r.EnforcementCosts, ct);
        return res.Ok ? Ok(new { amount = res.Value }) : Problem(statusCode: res.Status, detail: res.Error);
    }

    [Authorize(Roles = Roles.Collections)]
    [HttpPost("loans/{loanId:int}/enforcement")]
    public async Task<ActionResult> Enforce(int loanId, EnforcementRequest r, CancellationToken ct) => FromResult(await collections.StartEnforcementAsync(loanId, r.Kind, r.Notes, ct));

    [HttpGet("loans/{loanId:int}/enforcement")]
    public async Task<ActionResult> EnforcementRecords(int loanId, CancellationToken ct) =>
        Ok(await db.EnforcementRecords.AsNoTracking().Where(e => e.LoanId == loanId).OrderByDescending(e => e.CreatedAt).ToListAsync(ct));

    // ---- Loan state ----

    [HttpGet("loans/{loanId:int}/state-history")]
    public async Task<ActionResult> History(int loanId, CancellationToken ct) =>
        Ok(await db.LoanStateChanges.AsNoTracking().Where(s => s.LoanId == loanId).OrderByDescending(s => s.Id).ToListAsync(ct));

    [HttpPost("loans/{loanId:int}/transition")]
    public async Task<ActionResult> Transition(int loanId, TransitionRequest r, CancellationToken ct)
    {
        var res = await collections.TransitionAsync(loanId, r.To, r.Reason, r.Evidence, r.ComplianceApproved, false, ct);
        return res.Ok ? Ok(new { res.Value!.Id, res.Value.LoanNumber, res.Value.Status }) : Problem(statusCode: res.Status, detail: res.Error);
    }

    // ---- Debt review ----

    [HttpGet("debt-reviews")]
    public async Task<ActionResult> Reviews(CancellationToken ct) => Ok(await db.DebtReviewCases.AsNoTracking().OrderByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("customers/{customerId:int}/debt-reviews")]
    public async Task<ActionResult> OpenReview(int customerId, DebtReviewCaseRequest r, CancellationToken ct) =>
        FromResult(await collections.OpenDebtReviewAsync(customerId, r.ApplicationDate, r.Counsellor, r.Contact, r.LoanIds ?? [], ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("debt-reviews/{id:int}/termination-notice")]
    public async Task<ActionResult> Termination(int id, TerminationRequest r, CancellationToken ct) => FromResult(await collections.GiveTerminationNoticeAsync(id, r.On, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("debt-reviews/{id:int}/outcome")]
    public async Task<ActionResult> ReviewOutcome(int id, DebtReviewOutcomeRequest r, CancellationToken ct) => FromResult(await collections.RecordOutcomeAsync(id, r.Outcome, r.On, r.Notes, ct));

    // ---- Court and Tribunal orders ----

    [HttpGet("legal-orders")]
    public async Task<ActionResult> Orders([FromQuery] int? loanId, CancellationToken ct) =>
        Ok(await db.LegalOrders.AsNoTracking().Where(o => loanId == null || o.LoanId == loanId).OrderByDescending(o => o.RecordedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("loans/{loanId:int}/legal-orders")]
    public async Task<ActionResult> RecordOrder(int loanId, LegalOrderRequest r, CancellationToken ct) =>
        FromResult(await collections.RecordOrderAsync(new LegalOrder
        {
            LoanId = loanId, Type = r.Type, OrderDate = r.OrderDate, EffectiveFrom = r.EffectiveFrom, EffectiveTo = r.EffectiveTo, CopyReference = r.CopyReference ?? "",
            Notes = r.Notes, RestructureMonths = r.RestructureMonths, RestructureRatePercent = r.RestructureRatePercent, RestructureServiceFee = r.RestructureServiceFee
        }, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("legal-orders/{id:int}/decide")]
    public async Task<ActionResult> DecideOrder(int id, ApproveRequest r, CancellationToken ct) => FromResult(await collections.DecideOrderAsync(id, r.Approve, ct));

    // ---- Prescription ----

    [HttpGet("loans/{loanId:int}/prescription")]
    public async Task<ActionResult> Prescription(int loanId, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return NotFound();
        return Ok(new
        {
            view = await collections.PrescriptionAsync(loan, ct),
            events = await db.PrescriptionEvents.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Date).ToListAsync(ct)
        });
    }

    [Authorize(Roles = Roles.Collections)]
    [HttpPost("loans/{loanId:int}/prescription-events")]
    public async Task<ActionResult> PrescriptionEvent(int loanId, PrescriptionEventRequest r, CancellationToken ct) =>
        FromResult(await collections.RecordPrescriptionEventAsync(loanId, r.Type, r.Date, r.Note, ct));
}
