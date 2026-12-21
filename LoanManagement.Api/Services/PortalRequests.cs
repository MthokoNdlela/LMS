using System.Globalization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record PortalRequestResult(string Kind, int Id, string Reference, string Status, DateOnly? DueOn, string Message, bool ConfirmationSent);

public static class PortalRequestRules
{
    public static readonly string[] ComplaintCategories = ["Service", "Fees and charges", "My statement or balance", "Collections and contact", "My personal information", "Something else"];

    // A consumer may ask for these changes; the company decides. None of them changes a rate, a fee or the amount borrowed.
    public static readonly ChangeSubject[] RestructureSubjects = [ChangeSubject.ShortenTerm, ChangeSubject.ExtendTerm, ChangeSubject.ReduceInstalment, ChangeSubject.Other];

    public const string RestructurePrefix = "Consumer request (website): ";

    public static string Confirmation(string name, string summary, string reference, DateOnly? dueOn) =>
        $"Hello {name},\n\nWe have received your request: {summary}.\nReference: {reference}\n" +
        (dueOn is { } d ? $"We will answer you in writing by {d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.\n" : "This has been done.\n") +
        "You can follow your requests on the website under Account, then Requests. It costs you nothing to make a request.\n" +
        "If you did not make this request, please contact us right away.\n";
}

// ---- 10.9 Requests the consumer can make without phoning. Each one calls the service that already owns the rule and its timer. ----
public class PortalRequestService(
    AppDbContext db, PortalService portal, StatementService statements, OnlinePaymentService online, DisputeService disputes, ComplaintService complaints,
    ChangeService changes, DebitOrderService debit, DebitOrderAuthorityService authority, MarketingService marketing, ConsumerService consumers,
    JourneyService journey, CollectionsService collections, IDelivery delivery, IBusinessDays days, RecordsService? records = null)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<Loan?> OwnLoanAsync(int customerId, int loanId, CancellationToken ct) =>
        await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId && l.CustomerId == customerId, ct);

    // Every request is confirmed in writing through the consumer's chosen channel, and the confirmation lands in the inbox.
    private async Task<bool> ConfirmAsync(int customerId, string kind, string summary, string reference, DateOnly? due, int id, CancellationToken ct)
    {
        var customer = await db.Customers.FirstAsync(c => c.Id == customerId, ct);
        var text = PortalRequestRules.Confirmation($"{customer.FirstName} {customer.LastName}".Trim(), summary, reference, due);
        var record = await delivery.SendAsync(customer, null, "RequestConfirmation", id, Hashing.Sha(text), $"We received your request {reference}", text, false, ct);
        db.Audit("PortalRequest.Confirmed", record, $"{kind} {reference} via {record.Channel}");
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<ServiceResult<PortalRequestResult>> DoneAsync(int customerId, string kind, string summary, string reference, int id, DateOnly? due, string status, string message, CancellationToken ct)
    {
        var sent = await ConfirmAsync(customerId, kind, summary, reference, due, id, ct);
        return ServiceResult<PortalRequestResult>.Success(new PortalRequestResult(kind, id, reference, status, due, message, sent));
    }

    private static ServiceResult<PortalRequestResult> Fail(string error, int status = 409) => ServiceResult<PortalRequestResult>.Fail(error, status);

    // ---- 6.5 Balance or period statement ----

    public async Task<ServiceResult<PortalRequestResult>> BalanceAsync(int customerId, int loanId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var loan = await OwnLoanAsync(customerId, loanId, ct);
        if (loan is null) return Fail("Loan not found.", 404);
        if (from is not null && to is not null && to < from) return Fail("The end of the period cannot be before the start.", 422);
        if (to is not null && to > Today) return Fail("The period cannot end in the future.", 422);

        var request = await statements.RequestBalanceAsync(loanId, RequestChannel.Website, from, to, false, null, false, null, ct);
        if (!request.Ok) return Fail(request.Error!, request.Status);
        var r = request.Value!;
        if (r.Status == BalanceRequestStatus.NotRequired)
            return ServiceResult<PortalRequestResult>.Success(new PortalRequestResult("BalanceStatement", r.Id, $"BR-{r.Id:D6}", "Not needed", r.DueOn,
                "We sent you a written balance in the last few months. You can see your balance on your account page at any time. Contact us if you need another written copy.", false));

        // The statement is made from the ledger, so it can go out at once. The legal due date stays on the request.
        if ((await statements.DeliverBalanceAsync(r.Id, ct)).Ok) r = await db.BalanceRequests.AsNoTracking().FirstAsync(x => x.Id == r.Id, ct);
        return await DoneAsync(customerId, "BalanceStatement", $"a balance statement for loan {loan.LoanNumber}", $"BR-{r.Id:D6}", r.Id, r.DueOn,
            r.Status == BalanceRequestStatus.Delivered ? "Sent" : "Being prepared",
            r.Status == BalanceRequestStatus.Delivered ? "We sent your statement. You can also find it under Documents." : $"We are preparing your statement. You will have it by {r.DueOn:d MMMM yyyy}.", ct);
    }

    // ---- 6.6 Settlement quote ----

    public async Task<ServiceResult<PortalRequestResult>> SettlementAsync(int customerId, int loanId, DateOnly? date, CancellationToken ct)
    {
        var loan = await OwnLoanAsync(customerId, loanId, ct);
        if (loan is null) return Fail("Loan not found.", 404);
        var statement = await online.RequestStatementAsync(customerId, loanId, date ?? Today, ct);
        if (!statement.Ok) return Fail(statement.Error!, statement.Status);
        var s = statement.Value!;
        var quote = await db.SettlementQuotes.AsNoTracking().FirstAsync(q => q.Id == s.Id, ct);
        return await DoneAsync(customerId, "SettlementQuote", $"a settlement statement for loan {loan.LoanNumber}", s.Number, s.Id, quote.DueBy, "Sent",
            $"We sent your settlement statement. The amount of R{Money.Rand(s.Total)} is held until {s.ValidUntil:d MMMM yyyy}.", ct);
    }

    // ---- 6.7 Dispute of an entry ----

    public async Task<ServiceResult<PortalRequestResult>> DisputeAsync(int customerId, int loanId, string? reasons, List<long>? entryIds, decimal amount, CancellationToken ct)
    {
        var loan = await OwnLoanAsync(customerId, loanId, ct);
        if (loan is null) return Fail("Loan not found.", 404);
        if (string.IsNullOrWhiteSpace(reasons) || reasons.Trim().Length < 5) return Fail("Tell us which entry you dispute and why.", 422);
        if (reasons.Length > 2000) return Fail("Please keep the reasons under 2000 characters.", 422);
        if (amount < 0m || amount > 1_000_000_000m) return Fail("Enter the amount you dispute, or leave it empty.", 422);

        var ids = (entryIds ?? []).Distinct().ToList();
        if (ids.Count > 0 && await db.LedgerEntries.AsNoTracking().CountAsync(e => e.LoanId == loanId && ids.Contains(e.Id), ct) != ids.Count)
            return Fail("One of the entries is not on your account.", 422);

        var opened = await disputes.OpenAsync(loanId, RequestChannel.Website, reasons, ids, amount, null, ct);
        if (!opened.Ok) return Fail(opened.Error!, opened.Status);
        var d = opened.Value!;
        return await DoneAsync(customerId, "Dispute", $"a dispute about loan {loan.LoanNumber}", d.DisputeNumber, d.Id, d.ResponseDue, "Open",
            $"We have your dispute. We will answer you in writing by {d.ResponseDue:d MMMM yyyy}. Your dispute is on record from today.", ct);
    }

    // ---- 3.7 Reasons for a refusal ----

    public async Task<ServiceResult<PortalRequestResult>> ReasonsAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var result = await journey.RequestReasonsAsync(customerId, applicationId, ct);
        if (!result.Ok) return Fail(result.Error!, result.Status);
        var r = result.Value!;
        var delivered = r.Status == ReasonRequestStatus.Delivered;
        if (delivered)
            return ServiceResult<PortalRequestResult>.Success(new PortalRequestResult("ReasonsRequest", r.Id, $"RR-{r.Id:D6}", "Sent", r.DueOn, r.Message, true));
        return await DoneAsync(customerId, "ReasonsRequest", "the reason for our decision on your application", $"RR-{r.Id:D6}", r.Id, r.DueOn, "Being prepared", r.Message, ct);
    }

    // ---- 5.5 Replacement copy: one free copy of each document in a year ----

    public async Task<ServiceResult<PortalRequestResult>> CopyAsync(int customerId, string? documentKey, CancellationToken ct)
    {
        var doc = string.IsNullOrWhiteSpace(documentKey) ? null : await portal.ResolveAsync(customerId, documentKey.Trim(), ct);
        if (doc is null) return Fail("Document not found.", 404);

        CopyOutcome outcome;
        if (doc.DocumentType == Delivery.AgreementCopy)
        {
            var agreement = await db.CreditAgreements.Include(a => a.LoanApplication).ThenInclude(a => a.Customer).FirstAsync(a => a.Id == doc.DocumentId, ct);
            outcome = await delivery.SendReplacementAgreementCopyAsync(agreement, ct);
        }
        else
        {
            var customer = await db.Customers.FirstAsync(c => c.Id == customerId, ct);
            outcome = await delivery.SendReplacementCopyAsync(customer, doc.ApplicationId, doc.DocumentType, doc.DocumentId, doc.Hash, $"Copy of {doc.Title}", doc.Text, ct);
        }
        if (!outcome.Allowed) return Fail(outcome.Reason!);

        await db.SaveChangesAsync(ct);
        return ServiceResult<PortalRequestResult>.Success(new PortalRequestResult("ReplacementCopy", outcome.Record!.Id, doc.Reference, "Sent", null,
            $"We sent you a copy by {outcome.Record.Channel}. That was your free copy of this document for the year. You can still download it from Documents at any time.", true));
    }

    private async Task<bool> UserMatchesAsync(int customerId, int userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.CustomerId == customerId, ct);

    // ---- 10.2 Address and delivery preference ----

    public async Task<ServiceResult<PortalRequestResult>> PreferenceAsync(int customerId, int userId, PreferenceInput input, CancellationToken ct)
    {
        if (!await UserMatchesAsync(customerId, userId, ct)) return Fail("Account not found.", 404);
        var allowed = new[] { PreferenceKind.NoticeAddress, PreferenceKind.DocumentDelivery, PreferenceKind.NoticeEmail, PreferenceKind.Section129Delivery };
        if (!allowed.Contains(input.Kind)) return Fail("Choose the address, how we send documents, the notice email or how a default notice must be delivered.", 422);

        var saved = await consumers.SavePreferenceAsync(userId, input, ct);
        if (!saved.Ok) return Fail(saved.Error!, saved.Status);
        var record = await db.PreferenceRecords.AsNoTracking().Where(p => p.CustomerId == customerId).OrderByDescending(p => p.Id).FirstAsync(ct);
        var what = input.Kind switch
        {
            PreferenceKind.NoticeAddress => "a change of your address for notices",
            PreferenceKind.DocumentDelivery => "a change in how we send you documents",
            PreferenceKind.NoticeEmail => "a change of your email for notices",
            _ => "a change in how a default notice must be delivered to you"
        };
        return await DoneAsync(customerId, input.Kind == PreferenceKind.NoticeAddress ? "Address" : "DeliveryPreference", what, $"PF-{record.Id:D6}", record.Id, null, "Done",
            "Your choice is saved. We will use it from now on.", ct);
    }

    // ---- 8.1 Marketing options ----

    public async Task<ServiceResult<PortalRequestResult>> MarketingAsync(int customerId, bool telemarketing, bool listSharing, bool massMessages, bool limitIncreases, CancellationToken ct)
    {
        var pref = await marketing.SavePreferenceAsync(customerId, telemarketing, listSharing, massMessages, limitIncreases, "Website", ct);
        return await DoneAsync(customerId, "MarketingOptions", "a change of your marketing choices", $"MK-{pref.Id:D6}", pref.Id, null, "Done",
            "Your marketing choices are saved. We will follow them from now on.", ct);
    }

    // ---- 6.3 Debit order: cancel or change ----

    public Task<ServiceResult<DebitOrderScreen>> DebitOrderAsync(int customerId, int loanId, CancellationToken ct) => authority.ScreenAsync(customerId, loanId, ct);

    public async Task<ServiceResult<PortalRequestResult>> CancelDebitOrderAsync(int customerId, int loanId, string? reason, CancellationToken ct)
    {
        var loan = await OwnLoanAsync(customerId, loanId, ct);
        if (loan is null) return Fail("Loan not found.", 404);
        var active = await db.PaymentAuthorisations.AsNoTracking().Where(a => a.LoanId == loanId && a.CustomerId == customerId && a.Status == AuthorisationStatus.Active)
            .OrderByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        if (active is null) return Fail("There is no debit order on this loan.");

        var text = string.IsNullOrWhiteSpace(reason) ? "Cancelled by the consumer on the website." : $"Cancelled by the consumer on the website: {reason.Trim()}";
        var cancelled = await debit.CancelAsync(active.Id, true, text.Length > 500 ? text[..500] : text, ct);
        if (!cancelled.Ok) return Fail(cancelled.Error!, cancelled.Status);
        return await DoneAsync(customerId, "DebitOrderCancel", $"the cancellation of your debit order on loan {loan.LoanNumber}", $"DO-{active.Id:D6}", active.Id, null, "Done",
            "Your debit order is cancelled. We will not take any more money from your account. You can still pay on the website, and your instalments are still due.", ct);
    }

    // A new authority replaces the old one. It needs the wording read again and a fresh security code.
    public async Task<ServiceResult<PortalRequestResult>> ChangeDebitOrderAsync(int customerId, int userId, int loanId, bool agreed, string? wordingVersion, string? stepUpToken, CancellationToken ct)
    {
        var loan = await OwnLoanAsync(customerId, loanId, ct);
        if (loan is null || !await UserMatchesAsync(customerId, userId, ct)) return Fail("Loan not found.", 404);
        var changed = await authority.AgreeAsync(customerId, userId, loanId, agreed, wordingVersion, stepUpToken, ct);
        if (!changed.Ok) return Fail(changed.Error!, changed.Status);
        var id = changed.Value!.AuthorityId ?? 0;
        return await DoneAsync(customerId, "DebitOrderChange", $"a new debit order on loan {loan.LoanNumber}", $"DO-{id:D6}", id, null, "Done",
            "Your new debit order is set up. The old one has ended.", ct);
    }

    // ---- 2.3 Debt review notification ----

    public async Task<ServiceResult<PortalRequestResult>> DebtReviewAsync(int customerId, string? counsellor, string? contact, DateOnly? appliedOn, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(counsellor)) return Fail("Give the name of your debt counsellor.", 422);
        var on = appliedOn ?? Today;
        if (on > Today) return Fail("The date you applied cannot be in the future.", 422);
        if (on < new DateOnly(2007, 6, 1)) return Fail("Check the date you applied for debt review.", 422);
        if (await db.DebtReviewCases.AnyAsync(c => c.CustomerId == customerId && c.Status == DebtReviewCaseStatus.Open, ct))
            return Fail("We already have your debt review notice. Your debt counsellor will deal with us from here.");

        var opened = await collections.OpenDebtReviewAsync(customerId, on, counsellor.Trim(), contact?.Trim(), [], ct);
        if (!opened.Ok) return Fail(opened.Error!, opened.Status);
        var review = opened.Value!;

        // What the consumer told us is recorded as a declaration. A person checks it against the counsellor's notice.
        var customer = await db.Customers.FirstAsync(c => c.Id == customerId, ct);
        customer.DebtReviewSource = DebtReviewSource.CustomerDeclaration;
        db.StaffTasks.Add(new StaffTask
        {
            Kind = TaskKind.Other, Title = $"Check the debt review declared on the website by {customer.FirstName} {customer.LastName}: counsellor {counsellor.Trim()}",
            Details = "Ask the counsellor for the Form 17.1 notice and record it. Collection contact is paused meanwhile.", DueOn = await days.AddAsync(Today, 5, ct)
        });
        db.Audit("DebtReview.DeclaredByConsumer", review, $"Customer {customerId} told us on the website that {counsellor.Trim()} is their debt counsellor");
        await db.SaveChangesAsync(ct);

        return await DoneAsync(customerId, "DebtReview", "your debt review notice", $"DR-{review.Id:D6}", review.Id, review.TerminationDecisionDue, "Received",
            "Thank you for telling us. We have paused collection contact on your loans. We will check the details with your debt counsellor. You can still pay on the website.", ct);
    }

    // ---- 9.4 Complaint ----

    public async Task<ServiceResult<PortalRequestResult>> ComplaintAsync(int customerId, int? loanId, string? category, string? description, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length < 5) return Fail("Tell us what the complaint is about.", 422);
        if (description.Length > 4000) return Fail("Please keep the complaint under 4000 characters.", 422);
        var chosen = PortalRequestRules.ComplaintCategories.FirstOrDefault(c => c.Equals(category?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Something else";

        var loanIds = new List<int>();
        if (loanId is { } id)
        {
            if (await OwnLoanAsync(customerId, id, ct) is null) return Fail("Loan not found.", 404);
            loanIds.Add(id);
        }

        var opened = await complaints.OpenAsync(customerId, loanIds, chosen, description, "Website", null, ct);
        if (!opened.Ok) return Fail(opened.Error!, opened.Status);
        var c = opened.Value!;
        return await DoneAsync(customerId, "Complaint", "your complaint", c.Reference, c.Id, c.ResponseDue, "Open",
            $"We have your complaint. We will answer you in writing by {c.ResponseDue:d MMMM yyyy}.", ct);
    }

    // ---- 6.8 Restructure or term change: a request only ----

    public async Task<ServiceResult<PortalRequestResult>> RestructureAsync(int customerId, int loanId, ChangeSubject subject, string? description, CancellationToken ct)
    {
        var loan = await OwnLoanAsync(customerId, loanId, ct);
        if (loan is null) return Fail("Loan not found.", 404);
        if (!PortalRequestRules.RestructureSubjects.Contains(subject))
            return Fail("You can ask us to change the length of the loan or the instalment. The interest rate and fees can only change as the law and your agreement allow.", 422);
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length < 5) return Fail("Tell us what you would like and why.", 422);
        if (LoanStates.IsClosed(loan.Status)) return Fail("This loan is already closed.");

        // The request is recorded for a credit officer. Nothing about the agreement changes unless both sides agree in writing.
        var requested = await changes.RequestAsync(loanId, subject, PortalRequestRules.RestructurePrefix + description.Trim(), null, null, true, false, ct);
        if (requested.Value is null) return Fail(requested.Error ?? "The request could not be recorded.", requested.Status);
        var c = requested.Value;
        return await DoneAsync(customerId, "Restructure", $"your request to change the terms of loan {loan.LoanNumber}", $"CH-{c.Id:D6}", c.Id, null, "Received",
            "We have your request. A credit officer will look at it and contact you. Your agreement does not change unless we both agree in writing.", ct);
    }

    // ---- POPIA access: a copy of the information held about the consumer ----

    public async Task<ServiceResult<PortalRequestResult>> InformationAsync(int customerId, CancellationToken ct)
    {
        if (records is null) return Fail("This request is not available at the moment.", 503);
        if (await db.AccessRequests.AsNoTracking().AnyAsync(a => a.CustomerId == customerId && a.Status == AccessRequestStatus.Open, ct))
            return Fail("You already have a request for your information that we are still working on.");

        var request = await records.OpenAccessRequestAsync(customerId, ct);
        return await DoneAsync(customerId, "InformationRequest", "a copy of the personal information we hold about you", $"AR-{request.Id:D6}", request.Id, request.DueOn, "Being prepared",
            $"We have your request. We will give you a copy of your information by {request.DueOn:d MMMM yyyy}. It costs you nothing.", ct);
    }

    // ---- Every request in one list ----

    public async Task<List<PortalRequestView>> RequestsAsync(int customerId, CancellationToken ct)
    {
        var today = Today;
        var loans = await db.Loans.AsNoTracking().Where(l => l.CustomerId == customerId).Select(l => new { l.Id, l.LoanNumber }).ToListAsync(ct);
        var numbers = loans.ToDictionary(l => l.Id, l => l.LoanNumber);
        var loanIds = numbers.Keys.ToList();
        string? No(int id) => numbers.GetValueOrDefault(id);
        DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var list = new List<PortalRequestView>();

        foreach (var b in await db.BalanceRequests.AsNoTracking().Where(b => loanIds.Contains(b.LoanId)).ToListAsync(ct))
            list.Add(new("BalanceStatement", b.Id, $"BR-{b.Id:D6}", "Balance statement", b.Status switch
            {
                BalanceRequestStatus.Open => "Being prepared", BalanceRequestStatus.Delivered => "Sent", _ => "Not needed"
            }, b.RequestedAt, b.DueOn, b.Status == BalanceRequestStatus.Open && b.DueOn < today, No(b.LoanId),
                $"Period {b.PeriodFrom:yyyy-MM-dd} to {b.PeriodTo:yyyy-MM-dd}"));

        foreach (var q in await db.SettlementQuotes.AsNoTracking().Where(q => loanIds.Contains(q.LoanId)).ToListAsync(ct))
        {
            var open = q.DeliveredAt is null && q.Status == QuoteStatus.Open;
            list.Add(new("SettlementQuote", q.Id, q.QuoteNumber, "Settlement statement", open ? "Being prepared" : q.Status switch
            {
                QuoteStatus.Honoured => "Used", QuoteStatus.Superseded => "Replaced", QuoteStatus.Expired => "Expired", _ => q.ValidUntil >= today ? "Sent" : "Expired"
            }, q.RequestedAt, q.DueBy, open && q.DueBy < today, No(q.LoanId),
                $"R{Money.Rand(q.TotalCents)} as at {q.SettlementDate:yyyy-MM-dd}{(q.ValidUntil is { } v ? $", held until {v:yyyy-MM-dd}" : "")}"));
        }

        foreach (var d in await db.Disputes.AsNoTracking().Where(d => loanIds.Contains(d.LoanId)).ToListAsync(ct))
        {
            var waiting = d.AnsweredAt is null && d.Status != DisputeStatus.Closed;
            list.Add(new("Dispute", d.Id, d.DisputeNumber, "Dispute of an entry", d.Status switch
            {
                DisputeStatus.Open => "Open", DisputeStatus.Answered => "Answered", DisputeStatus.AlternativeDisputeResolution => "With an alternative dispute body",
                DisputeStatus.Tribunal => "With the Tribunal", _ => "Closed"
            }, d.CreatedAt, d.ResponseDue, waiting && d.ResponseDue < today, No(d.LoanId), d.Reasons.Length > 120 ? d.Reasons[..120] + "..." : d.Reasons));
        }

        foreach (var r in await db.ReasonRequests.AsNoTracking().Where(r => r.LoanApplication.CustomerId == customerId).ToListAsync(ct))
            list.Add(new("ReasonsRequest", r.Id, $"RR-{r.Id:D6}", "Reasons for a refusal", r.Status == ReasonRequestStatus.Delivered ? "Sent" : "Being prepared", r.RequestedAt,
                r.DueOn, r.Status != ReasonRequestStatus.Delivered && r.DueOn < today, null, "In writing, free of charge"));

        foreach (var c in await db.DeliveryRecords.AsNoTracking().Where(c => c.CustomerId == customerId && c.IsReplacementCopy).ToListAsync(ct))
            list.Add(new("ReplacementCopy", c.Id, $"{c.DocumentType}-{c.DocumentId}", "Replacement copy of a document", "Sent", c.SentAt, null, false, null, $"Sent by {c.Channel}"));

        var kinds = new[] { PreferenceKind.NoticeAddress, PreferenceKind.DocumentDelivery, PreferenceKind.NoticeEmail, PreferenceKind.Section129Delivery };
        foreach (var p in await db.PreferenceRecords.AsNoTracking().Where(p => p.CustomerId == customerId && kinds.Contains(p.Kind)).ToListAsync(ct))
            list.Add(new(p.Kind == PreferenceKind.NoticeAddress ? "Address" : "DeliveryPreference", p.Id, $"PF-{p.Id:D6}",
                p.Kind == PreferenceKind.NoticeAddress ? "Change of address for notices" : "Change of delivery preference", "Done", p.RecordedAt, null, false, null,
                p.Kind == PreferenceKind.NoticeAddress ? "Address changed" : p.Value));

        foreach (var m in await db.MarketingPreferences.AsNoTracking().Where(m => m.CustomerId == customerId).ToListAsync(ct))
            list.Add(new("MarketingOptions", m.Id, $"MK-{m.Id:D6}", "Marketing choices", "Done", m.ChosenAt, null, false, null, $"Wording {m.TextVersion}"));

        foreach (var a in await db.PaymentAuthorisations.AsNoTracking().Where(a => a.CustomerId == customerId).ToListAsync(ct))
        {
            if (a.Status == AuthorisationStatus.CancelledByConsumer && a.EndedAt is { } ended && a.EndedReason?.StartsWith("Replaced", StringComparison.Ordinal) != true)
                list.Add(new("DebitOrderCancel", a.Id, $"DO-{a.Id:D6}", "Debit order cancelled", "Done", ended, null, false, No(a.LoanId), $"Account {a.AccountMasked}"));
            if (a.ConsentedAt is { } consented)
                list.Add(new("DebitOrderChange", a.Id, $"DO-{a.Id:D6}", "Debit order set up or changed", "Done", consented, null, false, No(a.LoanId), $"Account {a.AccountMasked}"));
        }

        foreach (var c in await db.DebtReviewCases.AsNoTracking().Where(c => c.CustomerId == customerId).ToListAsync(ct))
            list.Add(new("DebtReview", c.Id, $"DR-{c.Id:D6}", "Debt review notice", c.Status switch
            {
                DebtReviewCaseStatus.Open => "Received", DebtReviewCaseStatus.TerminationNoticeGiven => "Ended by notice", _ => "Cleared"
            }, c.CreatedAt, c.TerminationDecisionDue, false, null, $"Counsellor {c.CounsellorName}"));

        foreach (var c in await db.Complaints.AsNoTracking().Where(c => c.CustomerId == customerId).ToListAsync(ct))
        {
            var open = c.Status is ComplaintStatus.Open or ComplaintStatus.InProgress;
            list.Add(new("Complaint", c.Id, c.Reference, "Complaint", c.Status switch
            {
                ComplaintStatus.Open => "Open", ComplaintStatus.InProgress => "We are working on it", ComplaintStatus.Resolved => "Answered", _ => "Closed"
            }, At(c.ReceivedOn), c.ResponseDue, open && c.ResponseDue < today, null, c.Category));
        }

        foreach (var c in await db.ChangeRequests.AsNoTracking().Where(c => loanIds.Contains(c.LoanId) && c.Description.StartsWith(PortalRequestRules.RestructurePrefix)).ToListAsync(ct))
            list.Add(new("Restructure", c.Id, $"CH-{c.Id:D6}", "Request to change the loan terms", "Received", c.RequestedAt, null, false, No(c.LoanId),
                "A credit officer will contact you. Nothing changes unless we both agree in writing."));

        foreach (var a in await db.AccessRequests.AsNoTracking().Where(a => a.CustomerId == customerId).ToListAsync(ct))
            list.Add(new("InformationRequest", a.Id, $"AR-{a.Id:D6}", "Copy of my personal information", a.Status == AccessRequestStatus.Answered ? "Ready" : "Being prepared",
                a.RequestedAt, a.DueOn, a.Status == AccessRequestStatus.Open && a.DueOn < today, null, "Free of charge"));

        return list.OrderByDescending(r => r.RequestedAt).Take(300).ToList();
    }
}
