using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Api.Controllers;

// Requirement 3.7: on request the consumer is told in writing the dominant reason for a refusal. Each request has an
// internal deadline, a letter made from an approved template, and proof of delivery.
[Route("api")]
public class ReasonsController(
    AppDbContext db, IAccess access, ICurrentUser user, ITemplates templates, IBusinessDays businessDays,
    IRegulatoryParameters parameters, IDelivery delivery, ILendingGate gate, IOptions<CompanyOptions> company,
    IOptions<BureauOptions> bureau) : ApiControllerBase
{
    private IQueryable<ReasonRequest> Requests =>
        db.ReasonRequests.Include(r => r.LoanApplication).ThenInclude(a => a.Customer);

    // The consumer's own request channel, or a staff member logging a request received by phone, mail or email.
    [HttpPost("loan-applications/{applicationId:int}/reason-requests")]
    public async Task<ActionResult<ReasonRequestResponse>> Create(int applicationId, ReasonRequestRequest request, CancellationToken ct)
    {
        var app = await db.LoanApplications.Include(a => a.Customer).FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null || !await access.CanAccessCustomerAsync(app.CustomerId, ct)) return NotFound();
        if (app.Status != ApplicationStatus.Declined)
            return ConflictProblem("Reasons can only be requested for an application that was declined.");
        if (await db.ReasonRequests.AnyAsync(r => r.LoanApplicationId == applicationId && r.Status != ReasonRequestStatus.Delivered, ct))
            return ConflictProblem("A request for reasons is already being handled.");

        var today = Today;
        var days = (await parameters.GetAsync(ParameterKeys.ReasonsLetterDays, today, ct))?.Value is { } v && int.TryParse(v, out var d) ? d : 5;
        var latest = await LatestDecisionAsync(applicationId, ct);
        var rr = new ReasonRequest
        {
            LoanApplication = app,
            RequestedVia = access.IsStaff ? (request.Via?.Trim() is { Length: > 0 } via ? via : "Staff") : "Website",
            DueOn = await businessDays.AddAsync(today, days, ct),
            DominantReasonCode = DominantCode(app, latest)
        };
        db.ReasonRequests.Add(rr);
        db.Audit("ReasonRequest.Logged", rr, $"{app.ApplicationNumber} via {rr.RequestedVia}; due {rr.DueOn:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetForApplication), new { applicationId }, ReasonRequestResponse.From(rr, access.IsStaff, today, app.Customer.PreferredLanguage));
    }

    [HttpGet("loan-applications/{applicationId:int}/reason-requests")]
    public async Task<ActionResult<IEnumerable<ReasonRequestResponse>>> GetForApplication(int applicationId, CancellationToken ct)
    {
        var customerId = await db.LoanApplications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => (int?)a.CustomerId).FirstOrDefaultAsync(ct);
        if (customerId is null || !await access.CanAccessCustomerAsync(customerId.Value, ct)) return NotFound();

        var list = await Requests.AsNoTracking().Where(r => r.LoanApplicationId == applicationId).OrderByDescending(r => r.RequestedAt).ToListAsync(ct);
        var today = Today;
        return Ok(list.Select(r => ReasonRequestResponse.From(r, access.IsStaff, today, r.LoanApplication.Customer.PreferredLanguage)));
    }

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("reason-requests")]
    public async Task<ActionResult<IEnumerable<ReasonRequestResponse>>> GetQueue([FromQuery] ReasonRequestStatus? status, CancellationToken ct)
    {
        var query = Requests.AsNoTracking();
        if (status is not null) query = query.Where(r => r.Status == status);
        var list = await query.OrderBy(r => r.Status == ReasonRequestStatus.Delivered).ThenBy(r => r.DueOn).ToListAsync(ct);
        var today = Today;
        return Ok(list.Select(r => ReasonRequestResponse.From(r, true, today, r.LoanApplication.Customer.PreferredLanguage)));
    }

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("reason-requests/report")]
    public async Task<ActionResult<ReasonReportResponse>> Report(CancellationToken ct)
    {
        var all = await db.ReasonRequests.AsNoTracking().ToListAsync(ct);
        var today = Today;
        var times = all.Where(r => r.DeliveredAt is not null).Select(r => (r.DeliveredAt!.Value - r.RequestedAt).TotalDays).ToList();
        return new ReasonReportResponse(all.Count, all.Count(r => r.Status == ReasonRequestStatus.Delivered),
            all.Count(r => r.Status != ReasonRequestStatus.Delivered), all.Count(r => r.Status != ReasonRequestStatus.Delivered && r.DueOn < today),
            times.Count == 0 ? null : Math.Round(times.Average(), 1), times.Count == 0 ? null : Math.Round(times.Max(), 1));
    }

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("reason-requests/{id:int}/letter")]
    public async Task<ActionResult<ReasonRequestResponse>> GenerateLetter(int id, CancellationToken ct)
    {
        var rr = await Requests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rr is null) return NotFound();
        if (rr.Status == ReasonRequestStatus.Delivered) return ConflictProblem("This letter has already been delivered.");

        var app = rr.LoanApplication;
        var latest = await LatestDecisionAsync(app.Id, ct);
        var code = DominantCode(app, latest);
        var isTest = (await gate.EvaluateAsync(ct)).IsTest;
        var language = app.Customer.PreferredLanguage;
        var template = await templates.ResolveAsync(TemplateType.ReasonLetter, language, !isTest, ct);
        if (template is null)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, detail: $"There is no approved reasons letter template in '{language}'.");

        var registration = await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == LendingRegistration.SingletonId, ct);
        GeneratedDocument letter;
        try
        {
            letter = DocumentGenerator.ReasonLetter(app, app.Customer, company.Value, bureau.Value, registration?.RegistrationNumber, isTest, !isTest, code, language, template);
        }
        catch (DocumentFieldMissingException ex)
        {
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, detail: ex.Message);
        }

        // A manual decline carries the credit officer's own reason after the standard wording.
        var text = latest is { IsManual: true, Outcome: DecisionOutcome.Declined, Reason: { Length: > 0 } officer } && code == "MANUAL_DECLINE"
            ? letter.Text.Replace(ReasonCatalogue.Plain(code, language), $"{ReasonCatalogue.Plain(code, language)} {officer}")
            : letter.Text;

        rr.DominantReasonCode = code;
        rr.LetterText = text;
        rr.LetterHash = DocumentGenerator.Hash(text);
        rr.TemplateVersion = letter.TemplateVersion;
        rr.LetterAt = DateTime.UtcNow;
        rr.HandledBy = user.Username;
        rr.Status = ReasonRequestStatus.LetterReady;
        db.Audit("ReasonRequest.LetterGenerated", rr, $"{code}; {letter.TemplateVersion}");
        await db.SaveChangesAsync(ct);
        return ReasonRequestResponse.From(rr, true, Today, language);
    }

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("reason-requests/{id:int}/deliver")]
    public async Task<ActionResult<ReasonRequestResponse>> Deliver(int id, DeliverReasonRequest request, CancellationToken ct)
    {
        var rr = await Requests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rr is null) return NotFound();
        if (rr.Status != ReasonRequestStatus.LetterReady) return ConflictProblem("Generate the letter before delivering it.");

        var customer = rr.LoanApplication.Customer;
        if (!string.IsNullOrWhiteSpace(request.Proof))
        {
            // Delivered another way (handed over, posted); the proof is recorded as given.
            rr.DeliveredVia = request.Channel ?? customer.PreferredDelivery;
            rr.DeliveryProof = request.Proof.Trim();
            db.DeliveryRecords.Add(new DeliveryRecord
            {
                Customer = customer, LoanApplicationId = rr.LoanApplicationId, DocumentType = "ReasonLetter", DocumentId = rr.Id,
                DocumentHash = rr.LetterHash ?? string.Empty, Channel = rr.DeliveredVia.Value, Proof = rr.DeliveryProof, SentBy = user.Username
            });
        }
        else
        {
            var record = await delivery.SendAsync(customer, rr.LoanApplicationId, "ReasonLetter", rr.Id, rr.LetterHash ?? string.Empty,
                $"Reasons for our decision on {rr.LoanApplication.ApplicationNumber}", rr.LetterText ?? string.Empty, false, ct);
            rr.DeliveredVia = record.Channel;
            rr.DeliveryProof = record.Proof;
        }

        rr.DeliveredAt = DateTime.UtcNow;
        rr.Status = ReasonRequestStatus.Delivered;
        rr.HandledBy = user.Username;
        db.Audit("ReasonRequest.Delivered", rr, $"via {rr.DeliveredVia}");
        await db.SaveChangesAsync(ct);
        return ReasonRequestResponse.From(rr, true, Today, customer.PreferredLanguage);
    }

    private Task<DecisionRecord?> LatestDecisionAsync(int applicationId, CancellationToken ct) =>
        db.DecisionRecords.AsNoTracking().Where(d => d.LoanApplicationId == applicationId)
            .OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).FirstOrDefaultAsync(ct)!;

    // One dominant reason, by the explicit priority rule: the decision engine's winner, or a credit officer's own decline.
    private static string DominantCode(LoanApplication app, DecisionRecord? latest) =>
        latest is { IsManual: true, Outcome: DecisionOutcome.Declined } && latest.DominantReasonCode != "UNDERSTANDING_NOT_CLEARED"
            ? "MANUAL_DECLINE"
            : latest?.DominantReasonCode ?? app.DecisionReasonCode ?? "MANUAL_DECLINE";
}
