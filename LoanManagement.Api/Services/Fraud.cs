using System.Globalization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record FraudOutcome(IReadOnlyList<FraudFlag> NewFlags, bool Refer);

public record MyCheckView(int Id, string Message, string Status, string? CorrectionNote, DateTime? CorrectionAt, DateTime CreatedAt);

public record FlagQueueItem(
    string Kind, int Id, int CustomerId, string Customer, int? ApplicationId, string? ApplicationNumber, string Code, string Detail,
    FlagStatus Status, DateTime CreatedAt, string? CorrectionNote, string? ReviewNote, string? ReviewedBy);

// ---- 10.13 Fraud and document flags: raising them, the consumer's route to correct a mistake, and the staff review ----
public class FraudService(AppDbContext db, IRegulatoryParameters parameters, ICurrentUser user)
{
    public const int MaxNote = 1000;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<int> IntAsync(string key, int fallback, CancellationToken ct) =>
        (await parameters.GetAsync(key, Today, ct))?.Value is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    private async Task<FraudThresholds> ThresholdsAsync(CancellationToken ct) => new(
        await IntAsync(ParameterKeys.FraudDeviceApplications24h, 3, ct),
        await IntAsync(ParameterKeys.FraudRapidReapplicationHours, 24, ct),
        await IntAsync(ParameterKeys.FraudRecentBankChangeHours, 24, ct));

    private async Task<FraudInput> GatherAsync(Customer customer, LoanApplication? app, string trigger, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var id = customer.Id;

        var sameId = string.IsNullOrWhiteSpace(customer.NationalIdNumber) ? [] :
            await db.Customers.AsNoTracking().Where(c => c.Id != id && c.NationalIdNumber == customer.NationalIdNumber).Select(c => c.Id).ToListAsync(ct);
        var samePhone = string.IsNullOrWhiteSpace(customer.Phone) ? [] :
            await db.Customers.AsNoTracking().Where(c => c.Id != id && c.Phone == customer.Phone).Select(c => c.Id).ToListAsync(ct);
        var email = customer.Email?.Trim().ToLowerInvariant();
        var sameEmail = string.IsNullOrEmpty(email) ? [] :
            await db.Customers.AsNoTracking().Where(c => c.Id != id && c.Email != null && c.Email.ToLower() == email).Select(c => c.Id).ToListAsync(ct);

        var tokens = await db.BankAccounts.AsNoTracking().Where(a => a.CustomerId == id && a.IsCurrent).Select(a => a.AccountToken).ToListAsync(ct);
        var sameBank = tokens.Count == 0 ? [] :
            await db.BankAccounts.AsNoTracking().Where(a => a.CustomerId != id && tokens.Contains(a.AccountToken)).Select(a => a.CustomerId).Distinct().ToListAsync(ct);

        List<int> sameDevice = [];
        var perDevice = 0;
        if (app?.DeviceHash is { Length: > 0 } hash)
        {
            var window = now.AddDays(-90);
            sameDevice = await db.LoanApplications.AsNoTracking().Where(a => a.DeviceHash == hash && a.CustomerId != id && a.CreatedAt >= window)
                .Select(a => a.CustomerId).Distinct().ToListAsync(ct);
            var since = now.AddHours(-24);
            perDevice = await db.LoanApplications.AsNoTracking().CountAsync(a => a.DeviceHash == hash && a.SubmittedAt != null && a.SubmittedAt >= since, ct);
        }

        double? sinceEarlier = null;
        if (app is not null)
        {
            var earlier = await db.LoanApplications.AsNoTracking().Where(a => a.CustomerId == id && a.Id != app.Id && a.SubmittedAt != null)
                .OrderByDescending(a => a.SubmittedAt).Select(a => a.SubmittedAt).FirstOrDefaultAsync(ct);
            if (earlier is { } e) sinceEarlier = ((app.SubmittedAt ?? now) - e).TotalHours;
        }

        var documentFlag = await db.DocumentFlags.AsNoTracking().AnyAsync(f => f.CustomerId == id && f.Status == FlagStatus.Open && f.Code != DocumentTamperRules.SizeAbnormal, ct);

        // Only a change counts: the first account a customer adds during onboarding is not a change.
        double? sinceBank = null;
        var accounts = await db.BankAccounts.AsNoTracking().Where(a => a.CustomerId == id).OrderByDescending(a => a.CreatedAt).Select(a => a.CreatedAt).ToListAsync(ct);
        if (accounts.Count > 1) sinceBank = ((app?.SubmittedAt ?? now) - accounts[0]).TotalHours;

        return new FraudInput(trigger, sameId, samePhone, sameEmail, sameBank, sameDevice, perDevice, sinceEarlier, documentFlag, sinceBank);
    }

    // Records each hit once per customer, code and other customer. A hit a credit officer has already cleared is not raised again.
    private async Task<FraudOutcome> RaiseAsync(Customer customer, LoanApplication? app, string trigger, CancellationToken ct)
    {
        var hits = FraudRules.Evaluate(await GatherAsync(customer, app, trigger, ct), await ThresholdsAsync(ct));
        var created = new List<FraudFlag>();
        var refer = false;

        foreach (var hit in hits)
        {
            // An overlap with another customer is one question, however many applications follow. A velocity hit belongs to one application.
            var appId = app?.Id;
            var existing = await db.FraudFlags.Where(f => f.CustomerId == customer.Id && f.Code == hit.Code && f.OtherCustomerId == hit.OtherCustomerId
                    && (hit.OtherCustomerId != null || f.LoanApplicationId == appId))
                .OrderByDescending(f => f.CreatedAt).FirstOrDefaultAsync(ct);
            if (existing is { Status: FlagStatus.Cleared }) continue;
            refer = true;
            if (existing is not null) continue;

            var flag = new FraudFlag
            {
                CustomerId = customer.Id, LoanApplicationId = app?.Id, OtherCustomerId = hit.OtherCustomerId, Trigger = trigger, Code = hit.Code,
                Signal = hit.Signal, Detail = hit.Detail
            };
            db.FraudFlags.Add(flag);
            db.Audit("FraudFlag.Raised", flag, $"{hit.Code} on customer {customer.Id} ({trigger}); rules {FraudRules.RuleVersion}");
            created.Add(flag);
        }
        if (created.Count > 0) await db.SaveChangesAsync(ct);
        return new FraudOutcome(created, refer);
    }

    // Moves an approved application to the referral queue. It is never declined here, and a decline that has already been
    // reached for another reason stays as it is.
    private async Task ReferAsync(LoanApplication app, string reason, CancellationToken ct)
    {
        if (app.Status != ApplicationStatus.Approved) return;

        app.Status = ApplicationStatus.UnderReview;
        app.DecidedAt = null;
        app.DecidedBy = null;
        app.DecisionReasonCode = "FRAUD_CHECK";
        app.DecisionReason = "A credit officer needs to check some details before this application can go further.";
        db.DecisionRecords.Add(new DecisionRecord
        {
            LoanApplication = app, DecidedBy = "fraud-rules", Outcome = DecisionOutcome.Referred, RuleVersion = FraudRules.RuleVersion,
            DominantReasonCode = "FRAUD_CHECK", DominantReason = app.DecisionReason, CanOfficerOverride = true, Reason = reason
        });
        db.Audit("LoanApplication.Referred", app, $"{FraudRules.RuleVersion}: {reason}");
        await db.SaveChangesAsync(ct);
    }

    // Runs when an application is submitted. Returns true when it went to a credit officer.
    public async Task<bool> CheckSubmissionAsync(LoanApplication app, CancellationToken ct)
    {
        var outcome = await RaiseAsync(app.Customer, app, FraudRules.Submit, ct);
        if (!outcome.Refer) return false;
        await ReferAsync(app, "Fraud rules matched", ct);
        return true;
    }

    // Runs when bank or contact details change. Any approved application that has not been signed is looked at again.
    public async Task CheckDetailsChangeAsync(int customerId, string trigger, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return;

        var open = await db.LoanApplications.Include(a => a.Customer).Where(a => a.CustomerId == customerId && a.Loan == null &&
            (a.Status == ApplicationStatus.Approved || a.Status == ApplicationStatus.UnderReview)).OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);
        var outcome = await RaiseAsync(customer, open, trigger, ct);
        if (outcome.Refer && open is not null) await ReferAsync(open, $"Fraud rules matched after a {trigger} change", ct);
    }

    // ---- The consumer's route to correct a mistake ----

    public async Task<List<MyCheckView>> MyChecksAsync(int customerId, CancellationToken ct) =>
        (await db.FraudFlags.AsNoTracking().Where(f => f.CustomerId == customerId && f.Status == FlagStatus.Open).OrderByDescending(f => f.CreatedAt).ToListAsync(ct))
        .Select(f => new MyCheckView(f.Id, FraudRules.ConsumerMessage, "Open", f.CorrectionNote, f.CorrectionAt, f.CreatedAt)).ToList();

    public async Task<ServiceResult<MyCheckView>> SubmitCorrectionAsync(int customerId, int flagId, string? note, CancellationToken ct)
    {
        var flag = await db.FraudFlags.FirstOrDefaultAsync(f => f.Id == flagId && f.CustomerId == customerId, ct);
        if (flag is null) return ServiceResult<MyCheckView>.Fail("We could not find that check.", 404);
        if (flag.Status != FlagStatus.Open) return ServiceResult<MyCheckView>.Fail("A credit officer has already looked at this check.");

        var text = note?.Trim() ?? "";
        if (text.Length < 5) return ServiceResult<MyCheckView>.Fail("Tell us what is wrong or what we should know.", 422);
        if (text.Length > MaxNote) return ServiceResult<MyCheckView>.Fail($"Please keep your note to {MaxNote} characters.", 422);

        flag.CorrectionNote = text;
        flag.CorrectionAt = DateTime.UtcNow;
        db.Audit("FraudFlag.CorrectionSubmitted", flag, $"Customer {customerId} sent a note ({text.Length} characters)");
        await db.SaveChangesAsync(ct);
        return ServiceResult<MyCheckView>.Success(new MyCheckView(flag.Id, FraudRules.ConsumerMessage, "Open", flag.CorrectionNote, flag.CorrectionAt, flag.CreatedAt));
    }

    // ---- The staff queue ----

    public async Task<List<FlagQueueItem>> QueueAsync(bool openOnly, CancellationToken ct)
    {
        var fraud = db.FraudFlags.AsNoTracking().Where(f => !openOnly || f.Status == FlagStatus.Open).OrderBy(f => f.CreatedAt).Take(300);
        var docs = db.DocumentFlags.AsNoTracking().Where(f => !openOnly || f.Status == FlagStatus.Open).OrderBy(f => f.CreatedAt).Take(300);

        var fraudRows = await fraud.ToListAsync(ct);
        var docRows = await docs.ToListAsync(ct);
        var customerIds = fraudRows.Select(f => f.CustomerId).Concat(docRows.Select(d => d.CustomerId)).Distinct().ToList();
        var names = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).Select(c => new { c.Id, c.FirstName, c.LastName }).ToDictionaryAsync(c => c.Id, c => $"{c.FirstName} {c.LastName}".Trim(), ct);
        var appIds = fraudRows.Select(f => f.LoanApplicationId).Concat(docRows.Select(d => d.LoanApplicationId)).Where(a => a != null).Select(a => a!.Value).Distinct().ToList();
        var numbers = await db.LoanApplications.AsNoTracking().Where(a => appIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.ApplicationNumber, ct);
        string? No(int? id) => id is { } v ? numbers.GetValueOrDefault(v) : null;

        return fraudRows.Select(f => new FlagQueueItem("Fraud", f.Id, f.CustomerId, names.GetValueOrDefault(f.CustomerId, ""), f.LoanApplicationId, No(f.LoanApplicationId),
                f.Code, f.Detail, f.Status, f.CreatedAt, f.CorrectionNote, f.ReviewNote, f.ReviewedBy))
            .Concat(docRows.Select(d => new FlagQueueItem("Document", d.Id, d.CustomerId, names.GetValueOrDefault(d.CustomerId, ""), d.LoanApplicationId, No(d.LoanApplicationId),
                d.Code, d.Detail, d.Status, d.CreatedAt, null, d.ReviewNote, d.ReviewedBy)))
            .OrderBy(i => i.CreatedAt).ToList();
    }

    // Staff clear a flag (it was a mistake or has an innocent explanation) or confirm it. Neither declines the application.
    public async Task<ServiceResult<FlagQueueItem>> ReviewAsync(string kind, int id, bool confirm, string? note, CancellationToken ct)
    {
        var text = note?.Trim() ?? "";
        if (text.Length < 5) return ServiceResult<FlagQueueItem>.Fail("Write what you checked and why you decided this.", 422);
        if (text.Length > 500) return ServiceResult<FlagQueueItem>.Fail("Please keep the note to 500 characters.", 422);
        var status = confirm ? FlagStatus.Confirmed : FlagStatus.Cleared;

        if (string.Equals(kind, "Fraud", StringComparison.OrdinalIgnoreCase))
        {
            var flag = await db.FraudFlags.FirstOrDefaultAsync(f => f.Id == id, ct);
            if (flag is null) return ServiceResult<FlagQueueItem>.Fail("Flag not found.", 404);
            if (flag.Status != FlagStatus.Open) return ServiceResult<FlagQueueItem>.Fail("This flag has already been reviewed.");
            flag.Status = status;
            flag.ReviewedBy = user.Username;
            flag.ReviewedAt = DateTime.UtcNow;
            flag.ReviewNote = text;
            db.Audit($"FraudFlag.{status}", flag, $"{flag.Code} on customer {flag.CustomerId}", text);
            await db.SaveChangesAsync(ct);
        }
        else if (string.Equals(kind, "Document", StringComparison.OrdinalIgnoreCase))
        {
            var flag = await db.DocumentFlags.FirstOrDefaultAsync(f => f.Id == id, ct);
            if (flag is null) return ServiceResult<FlagQueueItem>.Fail("Flag not found.", 404);
            if (flag.Status != FlagStatus.Open) return ServiceResult<FlagQueueItem>.Fail("This flag has already been reviewed.");
            flag.Status = status;
            flag.ReviewedBy = user.Username;
            flag.ReviewedAt = DateTime.UtcNow;
            flag.ReviewNote = text;
            db.Audit($"DocumentFlag.{status}", flag, $"{flag.Code} on document {flag.CustomerDocumentId}", text);
            await db.SaveChangesAsync(ct);
        }
        else return ServiceResult<FlagQueueItem>.Fail("Unknown kind of flag.", 422);

        var item = (await QueueAsync(false, ct)).First(i => i.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) && i.Id == id);
        return ServiceResult<FlagQueueItem>.Success(item);
    }
}
