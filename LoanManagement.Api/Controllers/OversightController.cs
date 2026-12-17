using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

public record MarketingRequest(bool OptOutTelemarketing, bool OptOutListSharing, bool OptOutMassMessages, bool DeclineLimitIncreases, string? Channel);
public record CommunicationRequest(CommunicationKind Kind, string Title, string Body, int LoanProductId, string Channel);
public record SendRequest(List<int> CustomerIds);
public record HoldRequest(int? CustomerId, int? LoanId, string Reason);
public record DeletionBody(int CustomerId, string Reason);
public record DisclosureRequest(string Recipient, string LegalBasis, string Purpose, string? Details);
public record ConsentRequest(string Purpose, bool Granted, string TextVersion);
public record PreListingRequest(string AdverseInformation);
public record ChallengeRequest(string Description);
public record ChallengeResolution(bool Upheld, string Evidence);
public record ComplaintBody(int CustomerId, List<int>? LoanIds, string Category, string Description, string Channel, int? DisputeId);
public record RouteRequest(ComplaintRoute Route, string? Reference, DateOnly? On);
public record ResolveComplaintRequest(string Outcome, decimal? Compensation, string? RootCause);
public record ResolveExceptionRequest(string Notes);

// Modules 8 and 9: marketing, records and privacy, bureau readiness, complaints, the compliance console and extracts.
[Route("api")]
public class OversightController(
    AppDbContext db, IAccess access, MarketingService marketing, RecordsService records, BureauService bureau, ComplaintService complaints,
    ComplianceMonitor monitor, CollectionsService collections, StatementService statements, ExtractService extracts, RecordIntegrityService integrity) : ApiControllerBase
{
    // ---- Marketing (8.1, 8.2) ----

    [HttpGet("customers/{customerId:int}/marketing-preference")]
    public async Task<ActionResult> Preference(int customerId, CancellationToken ct)
    {
        if (!await access.CanAccessCustomerAsync(customerId, ct)) return NotFound();
        return Ok(await marketing.CurrentAsync(customerId, ct));
    }

    [HttpPut("customers/{customerId:int}/marketing-preference")]
    public async Task<ActionResult> SavePreference(int customerId, MarketingRequest r, CancellationToken ct)
    {
        if (!await access.CanAccessCustomerAsync(customerId, ct)) return NotFound();
        return Ok(await marketing.SavePreferenceAsync(customerId, r.OptOutTelemarketing, r.OptOutListSharing, r.OptOutMassMessages, r.DeclineLimitIncreases,
            r.Channel ?? (access.IsStaff ? "Staff" : "Website"), ct));
    }

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("communications")]
    public async Task<ActionResult> Communications(CancellationToken ct) =>
        Ok(await db.CommunicationItems.AsNoTracking().OrderByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("communications/{id:int}/sends")]
    public async Task<ActionResult> Sends(int id, CancellationToken ct) =>
        Ok(await db.CommunicationSends.AsNoTracking().Where(s => s.CommunicationItemId == id).OrderByDescending(s => s.SentAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpPost("communications")]
    public async Task<ActionResult> CreateCommunication(CommunicationRequest r, CancellationToken ct) =>
        FromResult(await marketing.CreateAsync(r.Kind, r.Title, r.Body, r.LoanProductId, r.Channel, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("communications/{id:int}/approve")]
    public async Task<ActionResult> ApproveCommunication(int id, CancellationToken ct) => FromResult(await marketing.ApproveAsync(id, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("communications/{id:int}/send")]
    public async Task<ActionResult> SendCommunication(int id, SendRequest r, CancellationToken ct) => FromResult(await marketing.SendAsync(id, r.CustomerIds, ct));

    // ---- Records and privacy (9.1, 9.2) ----

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("legal-holds")]
    public async Task<ActionResult> Holds(CancellationToken ct) => Ok(await db.LegalHolds.AsNoTracking().OrderByDescending(h => h.PlacedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("legal-holds")]
    public async Task<ActionResult> PlaceHold(HoldRequest r, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(r.Reason) || (r.CustomerId is null && r.LoanId is null)
            ? Invalid(nameof(r.Reason), "Give a reason and a customer or loan.") : Ok(await records.PlaceHoldAsync(r.CustomerId, r.LoanId, r.Reason, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("legal-holds/{id:int}/release")]
    public async Task<ActionResult> ReleaseHold(int id, CancellationToken ct) => FromResult(await records.ReleaseHoldAsync(id, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("deletion-requests")]
    public async Task<ActionResult> Deletions(CancellationToken ct) => Ok(await db.DeletionRequests.AsNoTracking().OrderByDescending(d => d.RequestedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("deletion-requests")]
    public async Task<ActionResult> RequestDeletion(DeletionBody r, CancellationToken ct) => FromResult(await records.RequestDeletionAsync(r.CustomerId, r.Reason, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("deletion-requests/{id:int}/decide")]
    public async Task<ActionResult> DecideDeletion(int id, ApproveRequest r, CancellationToken ct) => FromResult(await records.DecideAsync(id, r.Approve, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("customers/{customerId:int}/privacy")]
    public async Task<ActionResult> Privacy(int customerId, CancellationToken ct) => Ok(new
    {
        disclosures = await db.Disclosures.AsNoTracking().Where(d => d.CustomerId == customerId).OrderByDescending(d => d.At).ToListAsync(ct),
        consents = await db.ConsentRecords.AsNoTracking().Where(c => c.CustomerId == customerId).OrderByDescending(c => c.At).ToListAsync(ct),
        accessRequests = await db.AccessRequests.AsNoTracking().Where(a => a.CustomerId == customerId).OrderByDescending(a => a.RequestedAt).ToListAsync(ct)
    });

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("customers/{customerId:int}/disclosures")]
    public async Task<ActionResult> Disclose(int customerId, DisclosureRequest r, CancellationToken ct) => Ok(await records.DiscloseAsync(customerId, r.Recipient, r.LegalBasis, r.Purpose, r.Details, ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpPost("customers/{customerId:int}/consents")]
    public async Task<ActionResult> Consent(int customerId, ConsentRequest r, CancellationToken ct) => Ok(await records.RecordConsentAsync(customerId, r.Purpose, r.Granted, r.TextVersion, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("customers/{customerId:int}/access-requests")]
    public async Task<ActionResult> OpenAccess(int customerId, CancellationToken ct) => Ok(await records.OpenAccessRequestAsync(customerId, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("access-requests/{id:int}/answer")]
    public async Task<ActionResult> AnswerAccess(int id, CancellationToken ct) => FromResult(await records.AnswerAccessRequestAsync(id, ct));

    // ---- Bureau (9.3) ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("bureau/events")]
    public async Task<ActionResult> BureauEvents(CancellationToken ct) => Ok(await db.BureauEvents.AsNoTracking().OrderByDescending(e => e.QueuedAt).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.FinanceTeam)]
    [HttpPost("bureau/submit")]
    public async Task<ActionResult> BureauSubmit(CancellationToken ct) => Ok(new { submitted = await bureau.SubmitDueAsync(Today, ct) });

    [Authorize(Roles = Roles.Staff)]
    [HttpPost("loans/{loanId:int}/bureau/queue")]
    public async Task<ActionResult> Queue(int loanId, [FromQuery] BureauEventType type, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId, ct);
        return loan is null ? NotFound() : Ok(await bureau.QueueAsync(loan, type, Today, ct));
    }

    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("loans/{loanId:int}/bureau/pre-listing-notice")]
    public async Task<ActionResult> PreListing(int loanId, PreListingRequest r, CancellationToken ct) => FromResult(await bureau.SendPreListingNoticeAsync(loanId, r.AdverseInformation, ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("bureau/challenges")]
    public async Task<ActionResult> Challenges(CancellationToken ct) => Ok(await db.BureauChallenges.AsNoTracking().OrderByDescending(c => c.RaisedOn).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpPost("loans/{loanId:int}/bureau/challenges")]
    public async Task<ActionResult> RaiseChallenge(int loanId, ChallengeRequest r, CancellationToken ct) => FromResult(await bureau.RaiseChallengeAsync(loanId, r.Description, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("bureau/challenges/{id:int}/resolve")]
    public async Task<ActionResult> ResolveChallenge(int id, ChallengeResolution r, CancellationToken ct) => FromResult(await bureau.ResolveChallengeAsync(id, r.Upheld, r.Evidence, ct));

    // ---- Complaints (9.4) ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("complaints")]
    public async Task<ActionResult> Complaints([FromQuery] bool openOnly = true, CancellationToken ct = default) =>
        Ok(await db.Complaints.AsNoTracking().Where(c => !openOnly || c.Status != ComplaintStatus.Closed).OrderBy(c => c.ResponseDue).Take(200).ToListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpPost("complaints")]
    public async Task<ActionResult> OpenComplaint(ComplaintBody r, CancellationToken ct) =>
        FromResult(await complaints.OpenAsync(r.CustomerId, r.LoanIds ?? [], r.Category, r.Description, r.Channel, r.DisputeId, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("complaints/{id:int}/route")]
    public async Task<ActionResult> RouteComplaint(int id, RouteRequest r, CancellationToken ct) => FromResult(await complaints.RouteAsync(id, r.Route, r.Reference, r.On, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("complaints/{id:int}/resolve")]
    public async Task<ActionResult> ResolveComplaint(int id, ResolveComplaintRequest r, CancellationToken ct) => FromResult(await complaints.ResolveAsync(id, r.Outcome, r.Compensation, r.RootCause, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("complaints/{id:int}/close")]
    public async Task<ActionResult> CloseComplaint(int id, CancellationToken ct) => FromResult(await complaints.CloseAsync(id, ct));

    // ---- Compliance console, dashboards and extracts (9.5 to 9.7) ----

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("compliance/tests")]
    public ActionResult Tests() => Ok(ComplianceMonitor.Tests.Select(t => new { id = t.Id, name = t.Name, section = t.Section }));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("compliance/exceptions")]
    public async Task<ActionResult> Exceptions([FromQuery] bool openOnly = true, CancellationToken ct = default) =>
        Ok(await db.ComplianceExceptions.AsNoTracking().Where(e => !openOnly || e.Status != ExceptionStatus.Resolved).OrderByDescending(e => e.Severity).ThenBy(e => e.DueOn).Take(300).ToListAsync(ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("compliance/runs")]
    public async Task<ActionResult> Runs(CancellationToken ct) => Ok(await db.ComplianceRuns.AsNoTracking().OrderByDescending(r => r.RunAt).Take(30).ToListAsync(ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("compliance/run")]
    public async Task<ActionResult> Run(CancellationToken ct) => Ok(await monitor.RunAsync(Today, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("compliance/exceptions/{id:int}/resolve")]
    public async Task<ActionResult> ResolveException(int id, ResolveExceptionRequest r, CancellationToken ct) => FromResult(await monitor.ResolveAsync(id, r.Notes, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("dashboard")]
    public async Task<ActionResult> Dashboard(CancellationToken ct) => Ok(new { metrics = await monitor.MetricsAsync(Today, ct), aging = await monitor.AgingAsync(ct) });

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("dashboard/metrics.csv")]
    public async Task<ActionResult> MetricsCsv([FromQuery] string? purpose, CancellationToken ct)
    {
        if (ExtractService.PurposeError(purpose) is { } error) return Invalid(nameof(purpose), error);
        var metrics = await monitor.MetricsAsync(Today, ct);
        var csv = Csv.Build(["key", "label", "value", "definition"], metrics.Select(m => new object?[] { m.Key, m.Label, m.Value, m.Definition }));
        var bytes = System.Text.Encoding.UTF8.GetBytes(csv);
        await extracts.RegisterAsync("Metrics", purpose!, "All metrics", metrics.Count, bytes, ct);
        return File(bytes, "text/csv", $"metrics-{Today:yyyyMMdd}.csv");
    }

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("loans/{loanId:int}/evidence")]
    public async Task<ActionResult> Evidence(int loanId, [FromQuery] string? purpose, CancellationToken ct) =>
        ExtractService.PurposeError(purpose) is { } error ? Invalid(nameof(purpose), error) : FromResult(await monitor.EvidenceAsync(loanId, ct));

    // ---- Inspection extracts (9.7). Each needs a purpose, which is recorded with the export. ----

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("export-purposes")]
    public ActionResult ExportPurposeList() => Ok(ExportPurposes.All);

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("loans/{loanId:int}/loan-file")]
    public async Task<ActionResult> LoanFile(int loanId, [FromQuery] string? purpose, CancellationToken ct) => Download(await extracts.LoanFileAsync(loanId, purpose, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("extracts/agreements.csv")]
    public async Task<ActionResult> AgreementsExtract([FromQuery] string? purpose, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        Download(await extracts.AgreementsAsync(purpose, from, to, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("extracts/declined-applications.csv")]
    public async Task<ActionResult> DeclinedExtract([FromQuery] string? purpose, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        Download(await extracts.DeclinedAsync(purpose, from, to, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("extracts/default-notices.csv")]
    public async Task<ActionResult> DefaultNoticesExtract([FromQuery] string? purpose, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        Download(await extracts.DefaultNoticesAsync(purpose, from, to, ct));

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("exports")]
    public async Task<ActionResult> ExportRegister(CancellationToken ct) => Ok(await db.ExportRecords.AsNoTracking().OrderByDescending(e => e.At).Take(200).ToListAsync(ct));

    // Recomputes the hash of every stored document and message and lists any that no longer match.
    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("records/integrity")]
    public async Task<ActionResult> Integrity(CancellationToken ct)
    {
        var failures = await integrity.VerifyAsync(ct);
        return Ok(new { checkedAt = DateTime.UtcNow, ok = failures.Count == 0, failures });
    }

    // ---- Marketing choices and breaches (8.1) ----

    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("marketing/opt-out-report")]
    public async Task<ActionResult> OptOutReport([FromQuery] string? purpose, CancellationToken ct)
    {
        if (ExtractService.PurposeError(purpose) is { } error) return Invalid(nameof(purpose), error);
        var report = await marketing.OptOutReportAsync(ct);
        await extracts.RegisterAsync("Opt-out report", purpose!, "All customers", report.OptOuts.Count + report.Breaches.Count,
            System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(report)), ct);
        return Ok(report);
    }

    private ActionResult Download(ServiceResult<ExportFile> result) =>
        result.Ok ? File(result.Value!.Content, result.Value.ContentType, result.Value.FileName) : FromResult(result);
}
