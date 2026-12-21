using System.Globalization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record SupportSearchRow(int CustomerId, string Name, string IdNumber, string Email, string? Mobile, bool HasAccount);

public record SupportAccount(
    string Email, bool EmailVerified, string? Mobile, bool MobileVerified, bool Locked, DateTime? LockedUntil, int FailedSignIns, DateTime? LastSignInAt,
    string UiLanguage, string DocumentLanguage, bool IdentityVerified, string? IdentityMethod);

public record SupportApplicationRow(
    int Id, string Number, string Status, string Stage, int LastStep, string? StepName, DateTime? LastSavedAt, DateTime? SubmittedAt, string Channel, int OpenFlags);

public record SupportDocumentRow(int Id, string Type, string FileName, string Status, DateTime UploadedAt, int OpenFlags);
public record SupportLoanRow(int Id, string Number, string Status, decimal Principal);
public record SupportBankRow(string Bank, string Account, string Status, DateTime? VerifiedAt, string? FailureReason, string? Payout);
public record SupportMessageRow(string Kind, string Channel, string Status, DateTime CreatedAt, DateTime? SentAt, DateTime? DeliveredAt, DateTime? ReadAt);
public record SupportFlagRow(string Kind, int Id, string Code, string Detail, string Status, DateTime CreatedAt, bool HasCorrection);
public record SupportNoteRow(int Id, string Text, string Author, DateTime CreatedAt);

public record SupportOverview(
    int CustomerId, string Name, string IdNumber, SupportAccount Account, IReadOnlyList<SupportApplicationRow> Applications,
    IReadOnlyList<SupportDocumentRow> Documents, IReadOnlyList<SupportLoanRow> Loans, SupportBankRow? Bank, IReadOnlyList<SupportMessageRow> Messages,
    IReadOnlyList<PortalRequestView> Requests, IReadOnlyList<SupportFlagRow> Flags, IReadOnlyList<SupportNoteRow> Notes);

public record StuckItem(string Kind, int CustomerId, string Customer, string Detail, DateTime Since, string? ApplicationNumber);
public record SupportActionResult(string Message);

public static class SupportRules
{
    public const int MinReason = 10;
    public static readonly string[] StepNames = ["", "Amount and term", "About you", "Income and expenses", "Declarations", "Documents", "Sent"];

    public static string? CheckReason(string? reason) =>
        (reason?.Trim().Length ?? 0) < MinReason ? $"Write the reason for this, at least {MinReason} characters." : null;

    public static string Mask(string value) =>
        value.Length <= 4 ? new string('*', value.Length) : new string('*', value.Length - 4) + value[^4..];
}

// ---- 10.14 The staff support console. Staff help the consumer; they never become the consumer. ----
//
// There is deliberately no "view as customer" and no way to sign in as the consumer: impersonation would make every action look
// like the consumer's own, break the proof that the consumer agreed (the one-time PIN and the signature belong to the consumer),
// and let staff see codes sent to the consumer. Staff see an overview built for support, and everything they do is logged
// under their own name with a reason. One-time codes are sent to the consumer and are never shown to staff.
public class SupportService(
    AppDbContext db, IAccess access, ICurrentUser user, ConsumerService consumers, PortalRequestService requests, IBusinessDays days, IRegulatoryParameters parameters)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<int> IntAsync(string key, int fallback, CancellationToken ct) =>
        (await parameters.GetAsync(key, Today, ct))?.Value is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    private string IdText(string id) => access.SeesFullIdentity ? id : SupportRules.Mask(id);

    // ---- Search ----

    public async Task<ServiceResult<List<SupportSearchRow>>> SearchAsync(string? query, CancellationToken ct)
    {
        var q = query?.Trim() ?? "";
        if (q.Length < 3) return ServiceResult<List<SupportSearchRow>>.Fail("Type at least 3 characters: a name, an identity number, an email address or a phone number.", 422);

        var digits = new string(q.Where(char.IsAsciiDigit).ToArray());
        var isNumber = digits.Length >= 6 && q.All(c => char.IsAsciiDigit(c) || c is ' ' or '+' or '-');
        var kind = q.Contains('@') ? "email" : isNumber ? (digits.Length == 13 ? "identity number" : "phone number") : "name";

        var customers = db.Customers.AsNoTracking();
        List<Customer> found;
        if (kind == "email")
        {
            var lower = q.ToLowerInvariant();
            found = await customers.Where(c => c.Email.ToLower().Contains(lower)).Take(25).ToListAsync(ct);
        }
        else if (kind == "identity number") found = await customers.Where(c => c.NationalIdNumber == digits).Take(25).ToListAsync(ct);
        else if (kind == "phone number")
        {
            var tail = digits.Length > 9 ? digits[^9..] : digits;
            found = await customers.Where(c => c.Phone != null && c.Phone.Contains(tail)).Take(25).ToListAsync(ct);
        }
        else
        {
            var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var query1 = customers;
            foreach (var part in parts) { var p = part.ToLowerInvariant(); query1 = query1.Where(c => c.FirstName.ToLower().Contains(p) || c.LastName.ToLower().Contains(p)); }
            found = await query1.OrderBy(c => c.LastName).ThenBy(c => c.FirstName).Take(25).ToListAsync(ct);
        }

        var ids = found.Select(c => c.Id).ToList();
        var withAccount = (await db.Users.AsNoTracking().Where(u => u.CustomerId != null && ids.Contains(u.CustomerId.Value)).Select(u => u.CustomerId!.Value).ToListAsync(ct)).ToHashSet();

        // What was typed is personal data, so only the kind of search and the number of matches are logged.
        db.AuditRequest("Support.Searched", $"Search by {kind}: {found.Count} found", true);
        await db.SaveChangesAsync(ct);

        return ServiceResult<List<SupportSearchRow>>.Success(found.Select(c => new SupportSearchRow(
            c.Id, $"{c.FirstName} {c.LastName}".Trim(), IdText(c.NationalIdNumber), c.Email, c.Phone is null ? null : ContactRules.MaskMobile(c.Phone), withAccount.Contains(c.Id))).ToList());
    }

    // ---- One customer ----

    private static string StageOf(LoanApplication a, bool hasQuotation, bool awaitingSignature) => a.Status switch
    {
        ApplicationStatus.Draft => $"Draft, at step {Math.Max(1, a.LastStep)} of 6",
        ApplicationStatus.Submitted => "Sent, waiting for assessment",
        ApplicationStatus.UnderReview => a.DecisionReasonCode == "FRAUD_CHECK" ? "With a credit officer (extra checks)" : "With a credit officer",
        ApplicationStatus.Approved when a.Loan is not null => "Signed, loan created",
        ApplicationStatus.Approved when awaitingSignature => "Agreement waiting for signature",
        ApplicationStatus.Approved when hasQuotation => "Quotation issued",
        ApplicationStatus.Approved => "Approved, no quotation yet",
        ApplicationStatus.Declined => "Declined",
        _ => "Withdrawn"
    };

    public async Task<ServiceResult<SupportOverview>> OverviewAsync(int customerId, CancellationToken ct)
    {
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId, ct);
        if (c is null) return ServiceResult<SupportOverview>.Fail("Customer not found.", 404);
        var account = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.CustomerId == customerId && u.Role == UserRole.Applicant, ct);
        var now = DateTime.UtcNow;

        var identity = await db.IdentityVerifications.AsNoTracking().Where(v => v.CustomerId == customerId && v.Result == VerificationResult.Passed)
            .OrderByDescending(v => v.VerifiedAt).FirstOrDefaultAsync(ct);
        var supportAccount = new SupportAccount(
            account?.Email ?? c.Email, account?.EmailVerifiedAt is not null, account?.Phone ?? c.Phone, account?.PhoneVerifiedAt is not null,
            account?.LockedUntil > now, account?.LockedUntil, account?.FailedSignIns ?? 0, account?.LastSignInAt, account?.UiLanguage ?? "en", c.PreferredLanguage,
            identity is not null, identity?.Method);

        var apps = await db.LoanApplications.AsNoTracking().Include(a => a.Loan).Where(a => a.CustomerId == customerId).OrderByDescending(a => a.CreatedAt).Take(20).ToListAsync(ct);
        var appIds = apps.Select(a => a.Id).ToList();
        var quoted = (await db.Quotations.AsNoTracking().Where(q => appIds.Contains(q.LoanApplicationId)).Select(q => q.LoanApplicationId).ToListAsync(ct)).ToHashSet();
        var signing = (await db.CreditAgreements.AsNoTracking().Where(a => appIds.Contains(a.LoanApplicationId) && a.Status == AgreementStatus.AwaitingSignature).Select(a => a.LoanApplicationId).ToListAsync(ct)).ToHashSet();

        var docFlags = await db.DocumentFlags.AsNoTracking().Where(f => f.CustomerId == customerId).ToListAsync(ct);
        var fraudFlags = await db.FraudFlags.AsNoTracking().Where(f => f.CustomerId == customerId || f.OtherCustomerId == customerId).OrderByDescending(f => f.CreatedAt).Take(30).ToListAsync(ct);
        var appRows = apps.Select(a => new SupportApplicationRow(
            a.Id, a.ApplicationNumber, a.Status.ToString(), StageOf(a, quoted.Contains(a.Id), signing.Contains(a.Id)), a.LastStep,
            a.Status == ApplicationStatus.Draft && a.LastStep is >= 1 and <= 6 ? SupportRules.StepNames[a.LastStep] : null, a.LastSavedAt, a.SubmittedAt, a.Channel.ToString(),
            fraudFlags.Count(f => f.LoanApplicationId == a.Id && f.Status == FlagStatus.Open) + docFlags.Count(f => f.LoanApplicationId == a.Id && f.Status == FlagStatus.Open))).ToList();

        var documents = (await db.CustomerDocuments.AsNoTracking().Where(d => d.CustomerId == customerId).OrderByDescending(d => d.UploadedAt).Take(50).ToListAsync(ct))
            .Select(d => new SupportDocumentRow(d.Id, d.Type.ToString(), d.FileName, d.Status.ToString(), d.UploadedAt, docFlags.Count(f => f.CustomerDocumentId == d.Id && f.Status == FlagStatus.Open))).ToList();

        var loans = await db.Loans.AsNoTracking().Where(l => l.CustomerId == customerId).OrderByDescending(l => l.CreatedAt).Take(20).ToListAsync(ct);
        var loanIds = loans.Select(l => l.Id).ToList();
        var payouts = await db.Payouts.AsNoTracking().Where(p => loanIds.Contains(p.LoanId)).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
        var bank = await db.BankAccounts.AsNoTracking().Where(b => b.CustomerId == customerId && b.IsCurrent).FirstOrDefaultAsync(ct);
        var payoutText = payouts.Count == 0 ? null : string.Join("; ", payouts.Take(3).Select(p => $"{loans.First(l => l.Id == p.LoanId).LoanNumber}: {p.Status}"));
        var bankRow = bank is null ? null : new SupportBankRow(bank.BankName, bank.AccountMasked, bank.Status.ToString(), bank.VerifiedAt, bank.FailureReason, payoutText);

        // Times only. What a message says is the consumer's business and is shown only through the inspection process.
        var messages = (await db.InboxMessages.AsNoTracking().Where(m => m.CustomerId == customerId).OrderByDescending(m => m.CreatedAt).Take(50).ToListAsync(ct))
            .Select(m => new SupportMessageRow(m.Kind.ToString(), m.Channel.ToString(), m.Status.ToString(), m.CreatedAt, m.SentAt, m.DeliveredAt, m.ReadAt)).ToList();

        var flagRows = fraudFlags.Select(f => new SupportFlagRow("Fraud", f.Id, f.Code, f.Detail, f.Status.ToString(), f.CreatedAt, f.CorrectionNote != null))
            .Concat(docFlags.Select(f => new SupportFlagRow("Document", f.Id, f.Code, f.Detail, f.Status.ToString(), f.CreatedAt, false)))
            .Concat((await db.DuplicateCandidates.AsNoTracking().Where(d => (d.CustomerId == customerId || d.OtherCustomerId == customerId) && d.Status == DuplicateStatus.Open).ToListAsync(ct))
                .Select(d => new SupportFlagRow("Duplicate", d.Id, d.Reason.ToString(), d.Detail, d.Status.ToString(), d.DetectedAt, false)))
            .OrderByDescending(f => f.CreatedAt).ToList();

        var notes = (await db.SupportNotes.AsNoTracking().Where(n => n.CustomerId == customerId).OrderByDescending(n => n.CreatedAt).Take(30).ToListAsync(ct))
            .Select(n => new SupportNoteRow(n.Id, n.Text, n.Author, n.CreatedAt)).ToList();

        db.AuditRead("Customer", customerId, $"Support overview by {user.Username}");
        await db.SaveChangesAsync(ct);

        return ServiceResult<SupportOverview>.Success(new SupportOverview(
            c.Id, $"{c.FirstName} {c.LastName}".Trim(), IdText(c.NationalIdNumber), supportAccount, appRows, documents,
            loans.Select(l => new SupportLoanRow(l.Id, l.LoanNumber, l.Status.ToString(), l.PrincipalAmount)).ToList(), bankRow, messages,
            await requests.RequestsAsync(customerId, ct), flagRows, notes));
    }

    // ---- Actions: each needs a reason and is logged under the staff member's name ----

    private async Task<(Customer? Customer, AppUser? Account)> LoadAsync(int customerId, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        var account = customer is null ? null : await db.Users.FirstOrDefaultAsync(u => u.CustomerId == customerId && u.Role == UserRole.Applicant, ct);
        return (customer, account);
    }

    private static ServiceResult<SupportActionResult> Fail(string message, int status = 409) => ServiceResult<SupportActionResult>.Fail(message, status);
    private static ServiceResult<SupportActionResult> Done(string message) => ServiceResult<SupportActionResult>.Success(new SupportActionResult(message));

    public async Task<ServiceResult<SupportActionResult>> UnlockAsync(int customerId, string? reason, CancellationToken ct)
    {
        if (SupportRules.CheckReason(reason) is { } bad) return Fail(bad, 422);
        var (customer, account) = await LoadAsync(customerId, ct);
        if (customer is null || account is null) return Fail("Customer or account not found.", 404);
        if (!SignInLockout.IsLocked(account.LockedUntil, DateTime.UtcNow)) return Fail("This account is not locked.");

        account.LockedUntil = null;
        account.FailedSignIns = 0;
        db.Audit("Support.AccountUnlocked", customer, $"Account of customer {customerId} unlocked", reason!.Trim());
        await db.SaveChangesAsync(ct);
        return Done("The account is unlocked. The person can try to sign in again.");
    }

    public async Task<ServiceResult<SupportActionResult>> ResendVerificationAsync(int customerId, bool mobile, string? reason, CancellationToken ct)
    {
        if (SupportRules.CheckReason(reason) is { } bad) return Fail(bad, 422);
        var (customer, account) = await LoadAsync(customerId, ct);
        if (customer is null || account is null) return Fail("Customer or account not found.", 404);

        var sent = await consumers.SendVerificationAsync(account.Id, mobile, ct);
        if (!sent.Ok) return Fail(sent.Error!, sent.Status);

        db.Audit("Support.VerificationResent", customer, $"{(mobile ? "Mobile" : "Email")} code sent to the consumer", reason!.Trim());
        await db.SaveChangesAsync(ct);
        return Done($"A new code was sent to the customer's {(mobile ? "cell phone" : "email address")}. It is not shown here: the customer reads it out or types it in.");
    }

    public async Task<ServiceResult<SupportActionResult>> SendRecoveryAsync(int customerId, string? reason, CancellationToken ct)
    {
        if (SupportRules.CheckReason(reason) is { } bad) return Fail(bad, 422);
        var (customer, account) = await LoadAsync(customerId, ct);
        if (customer is null || account is null || string.IsNullOrEmpty(account.Email)) return Fail("Customer or account not found.", 404);

        await consumers.StartRecoveryAsync(account.Email, ct);
        db.Audit("Support.RecoveryCodeSent", customer, "Password recovery code sent to the consumer's own email address", reason!.Trim());
        await db.SaveChangesAsync(ct);
        return Done("A recovery code was sent to the customer's own email address. The customer sets the new password; staff never see or set it.");
    }

    public async Task<ServiceResult<SupportNoteRow>> AddNoteAsync(int customerId, string? text, string? reason, CancellationToken ct)
    {
        var body = text?.Trim() ?? "";
        if (body.Length < 3) return ServiceResult<SupportNoteRow>.Fail("Write the note.", 422);
        if (body.Length > 2000) return ServiceResult<SupportNoteRow>.Fail("Please keep the note under 2000 characters.", 422);
        if (SupportRules.CheckReason(reason) is { } bad) return ServiceResult<SupportNoteRow>.Fail(bad, 422);
        var (customer, _) = await LoadAsync(customerId, ct);
        if (customer is null) return ServiceResult<SupportNoteRow>.Fail("Customer not found.", 404);

        var note = new SupportNote { CustomerId = customerId, Text = body, Reason = reason!.Trim(), Author = user.Username };
        db.SupportNotes.Add(note);
        db.Audit("Support.NoteAdded", note, $"Customer {customerId}", reason.Trim());
        await db.SaveChangesAsync(ct);
        return ServiceResult<SupportNoteRow>.Success(new SupportNoteRow(note.Id, note.Text, note.Author, note.CreatedAt));
    }

    public async Task<ServiceResult<SupportActionResult>> ConfirmIdentityAsync(int customerId, string? method, string? reason, CancellationToken ct)
    {
        if (SupportRules.CheckReason(reason) is { } bad) return Fail(bad, 422);
        if (string.IsNullOrWhiteSpace(method)) return Fail("Say how you checked the identity, for example the questions you asked.", 422);
        var (customer, _) = await LoadAsync(customerId, ct);
        if (customer is null) return Fail("Customer not found.", 404);

        var methodText = $"Manual check by credit officer: {method.Trim()}";
        var check = new IdentityVerification
        {
            CustomerId = customerId, Method = methodText.Length > 100 ? methodText[..100] : methodText,
            Result = VerificationResult.Passed, VerifiedBy = user.Username, Notes = reason!.Trim()
        };
        db.IdentityVerifications.Add(check);
        db.Audit("Support.IdentityConfirmed", customer, $"Identity confirmed manually for customer {customerId}", reason.Trim());
        await db.SaveChangesAsync(ct);
        return Done("The identity check is recorded under your name.");
    }

    // A request on the consumer's behalf. The consumer must have asked for it and must be told in writing, which the
    // request services already do. The consumer's own confirmation is a required box, so it cannot be skipped.
    public async Task<ServiceResult<PortalRequestResult>> CreateRequestAsync(
        int customerId, string? kind, int? loanId, int? applicationId, string? category, string? description, bool consumerConfirmed, string? reason, CancellationToken ct)
    {
        if (SupportRules.CheckReason(reason) is { } bad) return ServiceResult<PortalRequestResult>.Fail(bad, 422);
        if (!consumerConfirmed) return ServiceResult<PortalRequestResult>.Fail("The customer must confirm that they want this request before you make it.", 422);
        var (customer, _) = await LoadAsync(customerId, ct);
        if (customer is null) return ServiceResult<PortalRequestResult>.Fail("Customer not found.", 404);

        var result = (kind ?? "").Trim().ToLowerInvariant() switch
        {
            "balance" when loanId is { } l => await requests.BalanceAsync(customerId, l, null, null, ct),
            "settlement" when loanId is { } l => await requests.SettlementAsync(customerId, l, null, ct),
            "reasons" when applicationId is { } a => await requests.ReasonsAsync(customerId, a, ct),
            "complaint" => await requests.ComplaintAsync(customerId, loanId, category, description, ct),
            "information" => await requests.InformationAsync(customerId, ct),
            _ => ServiceResult<PortalRequestResult>.Fail("Choose balance, settlement, reasons, complaint or information, and give the loan or application where one is needed.", 422)
        };
        if (!result.Ok) return result;

        db.Audit("Support.RequestCreated", customer, $"{result.Value!.Kind} {result.Value.Reference} made for customer {customerId}; the customer confirmed it", reason!.Trim());
        await db.SaveChangesAsync(ct);
        return result;
    }

    // ---- The queue of people who are stuck ----

    public async Task<List<StuckItem>> StuckAsync(int? unverifiedDays, int? draftIdleDays, CancellationToken ct)
    {
        var verifyDays = Math.Max(0, unverifiedDays ?? await IntAsync(ParameterKeys.SupportUnverifiedDays, 3, ct));
        var idleDays = Math.Max(0, draftIdleDays ?? await IntAsync(ParameterKeys.SupportDraftIdleDays, 7, ct));
        var slaDays = await IntAsync(ParameterKeys.JourneyReferralResponseBusinessDays, 2, ct);
        var now = DateTime.UtcNow;
        var items = new List<StuckItem>();

        var verifyBefore = now.AddDays(-verifyDays);
        var unverified = await db.Users.AsNoTracking().Include(u => u.Customer)
            .Where(u => u.Role == UserRole.Applicant && u.Customer != null && u.CreatedAt <= verifyBefore && (u.PhoneVerifiedAt == null || u.EmailVerifiedAt == null)).OrderBy(u => u.CreatedAt).Take(200).ToListAsync(ct);
        items.AddRange(unverified.Select(u => new StuckItem("Unverified", u.CustomerId!.Value, $"{u.Customer!.FirstName} {u.Customer.LastName}".Trim(),
            $"Not verified: {string.Join(" and ", new[] { u.PhoneVerifiedAt == null ? "cell phone" : null, u.EmailVerifiedAt == null ? "email" : null }.Where(x => x != null))}", u.CreatedAt, null)));

        var idleBefore = now.AddDays(-idleDays);
        var drafts = await db.LoanApplications.AsNoTracking().Include(a => a.Customer)
            .Where(a => a.Status == ApplicationStatus.Draft && (a.LastSavedAt ?? a.CreatedAt) <= idleBefore).OrderBy(a => a.CreatedAt).Take(200).ToListAsync(ct);
        items.AddRange(drafts.Select(a => new StuckItem("DraftIdle", a.CustomerId, $"{a.Customer.FirstName} {a.Customer.LastName}".Trim(),
            $"Draft stopped at step {Math.Max(1, a.LastStep)} of 6", a.LastSavedAt ?? a.CreatedAt, a.ApplicationNumber)));

        var referred = await db.LoanApplications.AsNoTracking().Include(a => a.Customer)
            .Where(a => a.Status == ApplicationStatus.UnderReview && a.SubmittedAt != null && a.Loan == null).OrderBy(a => a.SubmittedAt).Take(200).ToListAsync(ct);
        var today = Today;
        foreach (var a in referred)
        {
            var due = await days.AddAsync(DateOnly.FromDateTime(a.SubmittedAt!.Value), slaDays, ct);
            if (due < today)
                items.Add(new StuckItem("ReferralLate", a.CustomerId, $"{a.Customer.FirstName} {a.Customer.LastName}".Trim(), $"Referred application was due an answer by {due:yyyy-MM-dd}", a.SubmittedAt.Value, a.ApplicationNumber));
        }

        db.AuditRequest("Support.QueueViewed", $"{items.Count} stuck customers (unverified {verifyDays} days, idle {idleDays} days, referral SLA {slaDays} business days)", true);
        await db.SaveChangesAsync(ct);
        return items.OrderBy(i => i.Since).ToList();
    }
}
