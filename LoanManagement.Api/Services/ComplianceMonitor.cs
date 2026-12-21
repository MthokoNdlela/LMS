using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record Finding(string TestId, string Key, int? LoanId, Severity Severity, string NcaSection, string Description, string Action, string Owner);

public record Metric(string Key, string Label, decimal Value, string Definition);

// ---- 9.5 The daily compliance tests, 9.6 dashboards and 9.7 inspection extracts ----

public class ComplianceMonitor(AppDbContext db, ICurrentUser user, IBusinessDays days, StatementService statements, CollectionsService collections)
{
    public static readonly (string Id, string Name, string Section)[] Tests =
    [
        ("T01", "A statement is overdue", "Section 108"),
        ("T02", "A balance statement request is overdue", "Section 110"),
        ("T03", "A settlement statement was not delivered in time", "Section 113"),
        ("T04", "A dispute is not answered in time", "Section 111"),
        ("T05", "A default notice has no proof of delivery", "Section 129(7)"),
        ("T06", "A loan is in enforcement without an enforcement record", "Section 130"),
        ("T07", "A loan is in enforcement while a dispute or debt review is open", "Sections 86 and 130"),
        ("T08", "A debt review decision is overdue", "Section 86(10)"),
        ("T09", "A complaint is not answered in time", "Company policy"),
        ("T10", "The ledger hash chain is broken", "Section 108"),
        ("T11", "A bureau update was not sent in time", "Regulation 19"),
        ("T12", "A personal information request is overdue", "POPIA section 23"),
        ("T13", "The audit log hash chain is broken", "Regulation 55"),
        ("T14", "A debit order was collected without authority", "Section 51 and Form 27"),
        ("T15", "A stored document or message no longer matches its hash", "Regulation 55"),
        ("T16", "Marketing was sent against a consumer's choice", "Sections 74 and 75"),
        ("T17", "The registration certificate is not stored or not confirmed as displayed", "Section 52(1)"),
        ("T18", "A required notice was not sent or delivered, or a consumer was contacted more than the weekly limit", "Sections 65, 96 and 129; requirement 10.11")
    ];

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<List<Finding>> TestAsync(DateOnly asOf, CancellationToken ct)
    {
        var f = new List<Finding>();

        foreach (var (loan, start, end) in await statements.DuePeriodsAsync(asOf, ct))
        {
            var late = await db.Statements.AnyAsync(s => s.LoanId == loan.Id && s.PeriodStart == start, ct);
            if (!late) f.Add(new("T01", $"{loan.Id}:{start:yyyyMMdd}", loan.Id, Severity.Medium, "Section 108", $"The statement for {loan.LoanNumber}, {start:yyyy-MM-dd} to {end:yyyy-MM-dd}, has not been issued.", "Run statement generation.", Roles.Finance));
        }

        foreach (var r in await db.BalanceRequests.AsNoTracking().Include(r => r.Loan).Where(r => r.Status == BalanceRequestStatus.Open && r.DueOn < asOf).ToListAsync(ct))
            f.Add(new("T02", r.Id.ToString(), r.LoanId, Severity.High, "Section 110", $"A balance statement for {r.Loan.LoanNumber} was due {r.DueOn:yyyy-MM-dd}.", "Deliver the statement now.", Roles.CollectionsAgent));

        foreach (var q in await db.SettlementQuotes.AsNoTracking().Include(q => q.Loan).Where(q => q.Status == QuoteStatus.Open && q.DeliveredAt == null && q.DueBy < asOf).ToListAsync(ct))
            f.Add(new("T03", q.Id.ToString(), q.LoanId, Severity.High, "Section 113", $"Settlement statement {q.QuoteNumber} for {q.Loan.LoanNumber} was due {q.DueBy:yyyy-MM-dd}.", "Deliver it now.", Roles.Finance));

        foreach (var d in await db.Disputes.AsNoTracking().Where(d => d.AnsweredAt == null && d.Status != DisputeStatus.Closed && d.ResponseDue < asOf).ToListAsync(ct))
            f.Add(new("T04", d.Id.ToString(), d.LoanId, Severity.High, "Section 111", $"Dispute {d.DisputeNumber} was due an answer on {d.ResponseDue:yyyy-MM-dd}.", "Answer the consumer in writing.", Roles.CollectionsAgent));

        foreach (var n in await db.DefaultNotices.AsNoTracking().Where(n => n.DeliveredOn == null).ToListAsync(ct))
        {
            var waited = (await days.CalendarAsync(ct)).CountBusinessDays(DateOnly.FromDateTime(n.CreatedAt), asOf);
            if (waited >= 10)
                f.Add(new("T05", n.Id.ToString(), n.LoanId, Severity.Medium, "Section 129(7)", $"Default notice {n.Id} was created {waited} business days ago and has no proof of delivery.", "Record the proof or resend the notice.", Roles.CollectionsAgent));
        }

        var enforcing = await db.Loans.AsNoTracking().Where(l => l.Status == LoanStatus.InEnforcement).ToListAsync(ct);
        foreach (var loan in enforcing)
        {
            if (!await db.EnforcementRecords.AnyAsync(e => e.LoanId == loan.Id, ct))
                f.Add(new("T06", loan.Id.ToString(), loan.Id, Severity.Critical, "Section 130", $"{loan.LoanNumber} is in enforcement without an enforcement record.", "Stop enforcement and review.", Roles.ComplianceOfficer));
            if (await db.Disputes.AnyAsync(d => d.LoanId == loan.Id && d.Status != DisputeStatus.Closed, ct)
                || await db.DebtReviewCases.AnyAsync(c => c.CustomerId == loan.CustomerId && c.Status == DebtReviewCaseStatus.Open, ct))
                f.Add(new("T07", loan.Id.ToString(), loan.Id, Severity.Critical, "Sections 86 and 130", $"{loan.LoanNumber} is in enforcement while a dispute or debt review is open.", "Stop enforcement now.", Roles.ComplianceOfficer));
        }

        foreach (var t in await db.StaffTasks.AsNoTracking().Where(t => !t.Done && t.Kind == TaskKind.DebtReviewTerminationDecision && t.DueOn < asOf).ToListAsync(ct))
            f.Add(new("T08", t.Id.ToString(), t.LoanId, Severity.Medium, "Section 86(10)", $"A debt review decision was due {t.DueOn:yyyy-MM-dd}: {t.Title}", "Decide and record the outcome.", Roles.ComplianceOfficer));

        foreach (var c in await db.Complaints.AsNoTracking().Where(c => c.Status == ComplaintStatus.Open && c.ResponseDue < asOf).ToListAsync(ct))
            f.Add(new("T09", c.Id.ToString(), null, Severity.Medium, "Company policy", $"Complaint {c.Reference} was due an answer on {c.ResponseDue:yyyy-MM-dd}.", "Respond or route the complaint.", Roles.ComplianceOfficer));

        foreach (var loanId in await db.LedgerEntries.AsNoTracking().Select(e => e.LoanId).Distinct().ToListAsync(ct))
        {
            var entries = await db.LedgerEntries.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).ToListAsync(ct);
            if (LedgerService.FirstBrokenEntry(entries) is { } broken)
                f.Add(new("T10", loanId.ToString(), loanId, Severity.Critical, "Section 108", $"The ledger chain for loan {loanId} breaks at entry {broken}.", "Investigate and restore from backup.", Roles.Administrator));
        }

        foreach (var e in await db.BureauEvents.AsNoTracking().Where(e => e.Status == BureauStatus.Pending && e.MustBeSentBy < asOf).ToListAsync(ct))
            f.Add(new("T11", e.Id.ToString(), e.LoanId, Severity.High, "Regulation 19", $"A {e.Type} update for loan {e.LoanId} was due to the bureau on {e.MustBeSentBy:yyyy-MM-dd}.", "Submit the queue.", Roles.Finance));

        foreach (var r in await db.AccessRequests.AsNoTracking().Where(r => r.Status == AccessRequestStatus.Open && r.DueOn < asOf).ToListAsync(ct))
            f.Add(new("T12", r.Id.ToString(), null, Severity.Medium, "POPIA section 23", $"A personal information request for customer {r.CustomerId} was due {r.DueOn:yyyy-MM-dd}.", "Answer the request.", Roles.ComplianceOfficer));

        var audit = AuditHasher.Verify(await db.AuditLogs.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct));
        if (!audit.IsValid) f.Add(new("T13", "chain", null, Severity.Critical, "Regulation 55", $"The audit log chain is broken: {audit.Message}", "Investigate immediately.", Roles.Administrator));

        foreach (var c in await db.CollectionItems.AsNoTracking().Include(c => c.Authorisation).Where(c => c.Allowed).ToListAsync(ct))
            if (c.Authorisation.Form27SentAt is null || c.Amount > c.Authorisation.MaxAmount || c.Authorisation.ReducedToWritingOn is null)
                f.Add(new("T14", c.Id.ToString(), c.LoanId, Severity.Critical, "Section 51 and Form 27", $"A debit of R{Money.Rand(c.Amount)} on {c.CollectionDate:yyyy-MM-dd} went out without full authority.", "Refund and review.", Roles.ComplianceOfficer));

        foreach (var x in await new RecordIntegrityService(db).VerifyAsync(ct))
            f.Add(new("T15", $"{x.Record}:{x.Id}", null, Severity.Critical, "Regulation 55", x.Detail, "Investigate and restore from backup.", Roles.Administrator));

        foreach (var b in await MarketingService.BreachesAsync(db, ct))
            f.Add(new("T16", $"{b.Kind}:{b.RecordId}", null, Severity.High, "Sections 74 and 75", $"{b.Detail} (customer {b.CustomerId}, {b.At:yyyy-MM-dd})", "Stop the campaign and tell the compliance officer.", Roles.ComplianceOfficer));

        var registration = await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(ct);
        var certificate = await db.RegistrationCertificates.AsNoTracking().OrderByDescending(c => c.Id).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        if (registration?.Status == RegistrationStatus.Registered && certificate is null)
            f.Add(new("T17", "certificate", null, Severity.Medium, "Section 52(1)", "The certificate of registration is not stored in the system.", "Upload the certificate.", Roles.ComplianceOfficer));
        var checkDays = int.TryParse((await new RegulatoryParameters(db).GetAsync(ParameterKeys.CertificateDisplayCheckDays, asOf, ct))?.Value, out var configuredDays) && configuredDays > 0 ? configuredDays : 90;
        foreach (var p in await db.Premises.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct))
            if (certificate is not null && CertificateDisplay.ReminderDue(p, certificate, asOf, checkDays))
                f.Add(new("T17", $"premises:{p.Id}", null, Severity.Low, "Section 52(1)", $"Nobody has confirmed that the certificate is on display at {p.Name}.", "Confirm the display at the premises.", Roles.ComplianceOfficer));

        await TestCommunicationsAsync(asOf, f, ct);
        return f;
    }

    // T18: a legally required notice that was never sent, and a consumer contacted more often than the weekly limit.
    private async Task TestCommunicationsAsync(DateOnly asOf, List<Finding> f, CancellationToken ct)
    {
        var limit = int.TryParse((await new RegulatoryParameters(db).GetAsync(ParameterKeys.MaxContactsPerWeek, asOf, ct))?.Value, out var configured) && configured > 0 ? configured : 3;
        var from = asOf.AddDays(-6).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var to = asOf.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var week = await db.InboxMessages.AsNoTracking().Where(m => m.CreatedAt >= from && m.CreatedAt < to).ToListAsync(ct);
        foreach (var group in week.GroupBy(m => m.CustomerId))
        {
            var contacts = ContactLimit.Count(group, asOf);
            if (contacts > limit)
                f.Add(new("T18", $"cap:{group.Key}", null, Severity.Medium, "Company policy; requirement 10.11",
                    $"Customer {group.Key} was contacted {contacts} times in the 7 days to {asOf:yyyy-MM-dd}. The limit is {limit}.", "Stop the messages and review what was sent.", Roles.ComplianceOfficer));
        }

        var cutoff = asOf.AddDays(-1).ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        foreach (var m in await db.InboxMessages.AsNoTracking().Where(m => m.IsRequiredNotice && (m.Status == InboxStatus.Queued || m.Status == InboxStatus.Failed) && m.CreatedAt <= cutoff).ToListAsync(ct))
            f.Add(new("T18", $"notice:{m.Id}", m.LoanId, Severity.High, "Sections 65 and 96", $"The required notice \"{m.Subject}\" for customer {m.CustomerId} was not sent ({m.Status}).",
                "Send the notice again by the route the law requires.", Roles.CollectionsAgent));

        var calendar = await days.CalendarAsync(ct);
        foreach (var c in await db.ChangeRequests.AsNoTracking().Include(c => c.Loan).Where(c => c.Status == ChangeStatus.NoticeScheduled && c.NoticeDeliveredAt == null).ToListAsync(ct))
            if (calendar.CountBusinessDays(DateOnly.FromDateTime(c.RequestedAt), asOf) >= 2)
                f.Add(new("T18", $"change:{c.Id}", c.LoanId, Severity.Medium, "Section 104 and requirement 6.8", $"The notice of change {c.Id} on {c.Loan.LoanNumber} has not been delivered. The change cannot start until it is.",
                    "Deliver the notice of change.", Roles.CreditOfficer));
    }

    private static int DueDays(Severity s) => s switch { Severity.Critical => 1, Severity.High => 5, Severity.Medium => 10, _ => 20 };

    // Records what was found. A finding that is no longer found is resolved; one past its due date is escalated.
    public async Task<ComplianceRun> RunAsync(DateOnly asOf, CancellationToken ct)
    {
        var findings = await TestAsync(asOf, ct);
        var existing = await db.ComplianceExceptions.Where(e => e.Status != ExceptionStatus.Resolved).ToListAsync(ct);

        foreach (var found in findings)
        {
            var current = existing.FirstOrDefault(e => e.TestId == found.TestId && e.Key == found.Key);
            if (current is null)
            {
                db.ComplianceExceptions.Add(new ComplianceException
                {
                    TestId = found.TestId, Key = found.Key, LoanId = found.LoanId, Severity = found.Severity, NcaSection = found.NcaSection,
                    Description = found.Description, RecommendedAction = found.Action, Owner = found.Owner, DetectedOn = asOf,
                    DueOn = asOf.AddDays(DueDays(found.Severity)), LastSeenOn = asOf
                });
            }
            else
            {
                current.LastSeenOn = asOf;
                current.Description = found.Description;
                if (asOf > current.DueOn) current.Escalated = true;
            }
        }
        foreach (var gone in existing.Where(e => !findings.Any(f => f.TestId == e.TestId && f.Key == e.Key)))
        {
            gone.Status = ExceptionStatus.Resolved;
            gone.ResolvedOn = asOf;
            gone.ResolutionNotes ??= "No longer found by the daily test.";
        }

        await db.SaveChangesAsync(ct);
        var open = await db.ComplianceExceptions.CountAsync(e => e.Status != ExceptionStatus.Resolved, ct);
        var run = new ComplianceRun
        {
            RunBy = user.UserId is null ? "system" : user.Username, TestsRun = Tests.Length, Findings = findings.Count,
            Critical = findings.Count(x => x.Severity == Severity.Critical), High = findings.Count(x => x.Severity == Severity.High),
            Medium = findings.Count(x => x.Severity == Severity.Medium), Low = findings.Count(x => x.Severity == Severity.Low), OpenExceptions = open
        };
        db.ComplianceRuns.Add(run);
        db.Audit("Compliance.Run", run, $"{run.Findings} finding(s), {open} open");
        await db.SaveChangesAsync(ct);
        return run;
    }

    public async Task<ServiceResult<ComplianceException>> ResolveAsync(int id, string notes, CancellationToken ct)
    {
        var e = await db.ComplianceExceptions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return ServiceResult<ComplianceException>.Fail("Exception does not exist.", 404);
        if (string.IsNullOrWhiteSpace(notes)) return ServiceResult<ComplianceException>.Fail("Record what was done.", 422);
        e.Status = ExceptionStatus.Resolved;
        e.ResolvedOn = Today;
        e.ResolutionNotes = notes.Trim();
        db.Audit("Compliance.ExceptionResolved", e, e.TestId, notes);
        await db.SaveChangesAsync(ct);
        return ServiceResult<ComplianceException>.Success(e);
    }

    // ---- 9.6 Dashboards: every figure carries its definition ----

    public async Task<List<Metric>> MetricsAsync(DateOnly asOf, CancellationToken ct)
    {
        var loans = await db.Loans.AsNoTracking().Include(l => l.Schedule).ToListAsync(ct);
        var open = loans.Where(l => !LoanStates.IsClosed(l.Status)).ToList();
        var inArrears = open.Where(l => StatementService.Arrears(l, asOf) > 0m).ToList();
        var book = open.Sum(l => l.OutstandingPrincipal);
        var arrearsBook = inArrears.Sum(l => l.OutstandingPrincipal);
        var thirty = DateTime.UtcNow.AddDays(-30);

        return
        [
            new("loans.open", "Open loans", open.Count, "Loans that are not settled, written off, terminated or closed."),
            new("book.principal", "Outstanding principal", book, "Principal not yet repaid on open loans."),
            new("arrears.count", "Loans in arrears", inArrears.Count, "Open loans with any instalment overdue."),
            new("arrears.rate", "Arrears rate (%)", book == 0m ? 0m : Math.Round(arrearsBook / book * 100m, 2), "Principal on loans in arrears as a share of outstanding principal."),
            new("arrears.amount", "Arrears amount", inArrears.Sum(l => StatementService.Arrears(l, asOf)), "Instalments due and unpaid."),
            new("enforcement.count", "Loans in enforcement", loans.Count(l => l.Status == LoanStatus.InEnforcement), "Loans whose state is InEnforcement."),
            new("debtreview.count", "Loans under debt review", loans.Count(l => l.Status == LoanStatus.UnderDebtReview), "Loans whose state is UnderDebtReview."),
            new("disputes.open", "Open disputes", await db.Disputes.CountAsync(d => d.Status != DisputeStatus.Closed, ct), "Disputes not yet closed. Each blocks enforcement."),
            new("complaints.open", "Open complaints", await db.Complaints.CountAsync(c => c.Status != ComplaintStatus.Closed, ct), "Complaints not yet closed."),
            new("statements.30d", "Statements issued, last 30 days", await db.Statements.CountAsync(s => s.GeneratedAt >= thirty, ct), "Statements generated in the last 30 days."),
            new("exceptions.open", "Open compliance exceptions", await db.ComplianceExceptions.CountAsync(e => e.Status != ExceptionStatus.Resolved, ct), "Findings from the daily tests that are not resolved."),
            new("exceptions.critical", "Open critical exceptions", await db.ComplianceExceptions.CountAsync(e => e.Status != ExceptionStatus.Resolved && e.Severity == Severity.Critical, ct), "Open findings of the highest severity."),
            new("bureau.pending", "Bureau updates waiting", await db.BureauEvents.CountAsync(e => e.Status == BureauStatus.Pending || e.Status == BureauStatus.Held, ct), "Bureau updates queued or held."),
            new("approvals.pending", "Approvals waiting", await db.AdverseActionRequests.CountAsync(a => a.Status == AdverseActionStatus.Pending, ct)
                + await db.LegalOrders.CountAsync(o => o.Status == LegalOrderStatus.PendingApproval, ct)
                + await db.DeletionRequests.CountAsync(d => d.Status == DeletionStatus.Pending, ct), "Adverse actions, court orders and deletions waiting for a second person.")
        ];
    }

    public async Task<Dictionary<string, int>> AgingAsync(CancellationToken ct)
    {
        var episodes = await db.DefaultEpisodes.AsNoTracking().Where(e => e.ClosedOn == null).ToListAsync(ct);
        return DefaultAging.Buckets.ToDictionary(b => b, b => episodes.Count(e => e.Bucket == b));
    }

    // ---- 9.7 Inspection extract for one loan ----

    public async Task<ServiceResult<object>> EvidenceAsync(int loanId, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().Include(l => l.Schedule).Include(l => l.Payments).FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<object>.Fail("Loan does not exist.", 404);
        db.AuditRead("Loan", loanId, "Inspection extract");
        await db.SaveChangesAsync(ct);

        var extract = new
        {
            generatedAt = DateTime.UtcNow,
            generatedBy = user.Username,
            loan = new { loan.LoanNumber, loan.PrincipalAmount, loan.MonthlyInterestRatePercent, loan.TermMonths, loan.Status, loan.DisbursementDate, loan.ClosedOn, loan.IsTest },
            schedule = loan.Schedule.OrderBy(s => s.InstallmentNumber).Select(s => new { s.InstallmentNumber, s.DueDate, s.PrincipalDue, s.InterestDue, s.FeesDue, s.PrincipalPaid, s.InterestPaid, s.FeesPaid }),
            payments = loan.Payments.Select(p => new { p.Id, p.Amount, p.PaymentDate, p.Method, p.ReversedAt, p.ReversalReason, p.IsSettlement }),
            ledger = await db.LedgerEntries.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).Select(e => new { e.Id, e.Type, e.Direction, e.AmountCents, e.ValueDate, e.Reference, e.Hash }).ToListAsync(ct),
            statements = await db.Statements.AsNoTracking().Where(s => s.LoanId == loanId).Select(s => new { s.StatementNumber, s.PeriodStart, s.PeriodEnd, s.ClosingCents, s.Hash, s.DeliveredAt, s.DeliveryProof }).ToListAsync(ct),
            disputes = await db.Disputes.AsNoTracking().Where(d => d.LoanId == loanId).Select(d => new { d.DisputeNumber, d.ReceivedOn, d.ResponseDue, d.AnsweredAt, d.Status }).ToListAsync(ct),
            notices = await db.DefaultNotices.AsNoTracking().Where(n => n.LoanId == loanId).Select(n => new { n.Id, n.CreatedAt, n.Method, n.DeliveredOn, n.TrackingReference, n.PostalConfirmation, n.RecipientName, n.Hash }).ToListAsync(ct),
            enforcement = await db.EnforcementRecords.AsNoTracking().Where(e => e.LoanId == loanId).ToListAsync(ct),
            stateHistory = await db.LoanStateChanges.AsNoTracking().Where(s => s.LoanId == loanId).OrderBy(s => s.Id).ToListAsync(ct),
            termVersions = await db.LoanTermVersions.AsNoTracking().Where(v => v.LoanId == loanId).Select(v => new { v.Version, v.EffectiveFrom, v.Source, v.MonthlyRatePercent }).ToListAsync(ct),
            settlementQuotes = await db.SettlementQuotes.AsNoTracking().Where(q => q.LoanId == loanId).Select(q => new { q.QuoteNumber, q.TotalCents, q.DeliveredAt, q.ValidUntil, q.Status }).ToListAsync(ct),
            audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "Loan" && a.EntityId == loanId).OrderBy(a => a.Id).Select(a => new { a.Timestamp, a.Username, a.Action, a.Details, a.Hash }).ToListAsync(ct)
        };
        return ServiceResult<object>.Success(extract);
    }
}
