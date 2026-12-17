using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record ExportFile(string FileName, string ContentType, byte[] Content, int Rows, string Hash);

public record LoanFileIndexEntry(string Section, int Records, string Sha256);

// ---- 9.2 and 9.7 Exports with a purpose, portfolio extracts and the loan file package ----

public class ExtractService(AppDbContext db, ICurrentUser user)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string? PurposeError(string? purpose) =>
        ExportPurposes.Normalise(purpose) is null
            ? $"Choose the purpose of this export. It must be one of: {string.Join("; ", ExportPurposes.All)}." : null;

    // Every export is written to the export register and the audit log, with the purpose given.
    public async Task RegisterAsync(string kind, string purpose, string scope, int rows, byte[] content, CancellationToken ct)
    {
        var record = new ExportRecord
        {
            Kind = kind, Purpose = ExportPurposes.Normalise(purpose) ?? purpose, Scope = scope, RowCount = rows,
            ContentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)),
            ExportedBy = user.Username, ExportedByUserId = user.UserId
        };
        db.ExportRecords.Add(record);
        db.Audit("Export.Created", record, $"{kind}: {rows} row(s). {scope}", record.Purpose);
        await db.SaveChangesAsync(ct);
    }

    private async Task<ServiceResult<ExportFile>> CsvAsync(
        string kind, string fileStem, string? purpose, string scope, IReadOnlyList<string> headers, IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(Csv.Build(headers, rows));
        await RegisterAsync(kind, purpose!, scope, rows.Count, bytes, ct);
        return ServiceResult<ExportFile>.Success(new ExportFile($"{fileStem}-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv", "text/csv", bytes, rows.Count,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))));
    }

    private static string Range(DateOnly? from, DateOnly? to) => $"From {from?.ToString("yyyy-MM-dd") ?? "the start"} to {to?.ToString("yyyy-MM-dd") ?? "today"}";

    private static bool InRange(DateTime? at, DateOnly? from, DateOnly? to) =>
        at is { } t && (from is null || DateOnly.FromDateTime(t) >= from) && (to is null || DateOnly.FromDateTime(t) <= to);

    // All signed agreements with category, rate, fees and dates.
    public async Task<ServiceResult<ExportFile>> AgreementsAsync(string? purpose, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (PurposeError(purpose) is { } error) return ServiceResult<ExportFile>.Fail(error, 422);

        var agreements = (await db.CreditAgreements.AsNoTracking().Include(a => a.Quotation).Include(a => a.LoanApplication).ThenInclude(a => a.Customer)
            .Where(a => a.Status == AgreementStatus.Signed).OrderBy(a => a.SignedAt).ToListAsync(ct))
            .Where(a => InRange(a.SignedAt, from, to)).ToList();
        var applicationIds = agreements.Select(a => a.LoanApplicationId).ToList();
        var loans = await db.Loans.AsNoTracking().Where(l => applicationIds.Contains(l.LoanApplicationId)).ToDictionaryAsync(l => l.LoanApplicationId, ct);

        var rows = agreements.Select(a =>
        {
            var q = a.Quotation;
            loans.TryGetValue(a.LoanApplicationId, out var loan);
            var customer = a.LoanApplication.Customer;
            return new object?[]
            {
                a.AgreementNumber, loan?.LoanNumber, customer.Id, $"{customer.FirstName} {customer.LastName}".Trim(), a.SignedAt, a.SignatureMethod,
                a.SigningPlace, a.OriginationChannel, q.SizeCategory, q.SubSector, q.Principal, q.TermMonths, q.MonthlyRatePercent, q.AnnualEquivalentPercent,
                q.InitiationFee, q.ServiceFeePerMonth, q.Insurance, q.InsurancePremiumPerMonth, q.VatOnFees, q.TotalCostOfCredit, q.TotalRepayable,
                loan?.DisbursementDate, loan?.Status, a.IsTest
            };
        }).ToList();

        return await CsvAsync("Agreements", "agreements", purpose, Range(from, to), [
            "AgreementNumber", "LoanNumber", "CustomerId", "Customer", "SignedAt", "SignatureMethod", "SigningPlace", "OriginationChannel",
            "SizeCategory", "SubSector", "Principal", "TermMonths", "MonthlyRatePercent", "AnnualEquivalentPercent", "InitiationFee", "ServiceFeePerMonth",
            "Insurance", "InsurancePremiumPerMonth", "VatOnFees", "TotalCostOfCredit", "TotalRepayable", "DisbursementDate", "LoanStatus", "IsTest"], rows, ct);
    }

    // All declined applications with the reason and whether the consumer was told.
    public async Task<ServiceResult<ExportFile>> DeclinedAsync(string? purpose, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (PurposeError(purpose) is { } error) return ServiceResult<ExportFile>.Fail(error, 422);

        var apps = (await db.LoanApplications.AsNoTracking().Where(a => a.Status == ApplicationStatus.Declined).OrderBy(a => a.DecidedAt).ToListAsync(ct))
            .Where(a => InRange(a.DecidedAt, from, to)).ToList();
        var ids = apps.Select(a => a.Id).ToList();
        var decisions = (await db.DecisionRecords.AsNoTracking().Where(d => ids.Contains(d.LoanApplicationId)).ToListAsync(ct))
            .GroupBy(d => d.LoanApplicationId).ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).First());
        var reasons = (await db.ReasonRequests.AsNoTracking().Where(r => ids.Contains(r.LoanApplicationId)).ToListAsync(ct))
            .GroupBy(r => r.LoanApplicationId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Id).First());

        var rows = apps.Select(a =>
        {
            decisions.TryGetValue(a.Id, out var d);
            reasons.TryGetValue(a.Id, out var r);
            return new object?[]
            {
                a.ApplicationNumber, a.CustomerId, a.Channel, a.RequestedAmount, a.TermMonths, a.SubmittedAt, a.DecidedAt, a.DecidedBy,
                d?.DominantReasonCode ?? a.DecisionReasonCode, d?.DominantReason ?? a.DecisionReason, d?.IsManual, d?.RuleVersion,
                r?.RequestedAt, r?.DeliveredAt, r?.DeliveryProof
            };
        }).ToList();

        return await CsvAsync("Declined applications", "declined-applications", purpose, Range(from, to), [
            "ApplicationNumber", "CustomerId", "Channel", "RequestedAmount", "TermMonths", "SubmittedAt", "DecidedAt", "DecidedBy",
            "ReasonCode", "Reason", "ManualDecision", "RuleVersion", "ReasonsRequestedAt", "ReasonsDeliveredAt", "ReasonsDeliveryProof"], rows, ct);
    }

    // All default notices with their proof of delivery.
    public async Task<ServiceResult<ExportFile>> DefaultNoticesAsync(string? purpose, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (PurposeError(purpose) is { } error) return ServiceResult<ExportFile>.Fail(error, 422);

        var notices = (await db.DefaultNotices.AsNoTracking().OrderBy(n => n.CreatedAt).ToListAsync(ct)).Where(n => InRange(n.CreatedAt, from, to)).ToList();
        var loanIds = notices.Select(n => n.LoanId).Distinct().ToList();
        var loans = await db.Loans.AsNoTracking().Where(l => loanIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);

        var rows = notices.Select(n => new object?[]
        {
            n.Id, loans.GetValueOrDefault(n.LoanId)?.LoanNumber, n.CreatedAt, n.CreatedBy, n.Method, n.Address, n.DeliveredOn is not null,
            n.DeliveredOn, n.TrackingReference, n.PostalConfirmation, n.RecipientName, n.CourtesyEmailAt, n.Response, n.ResponseOn, n.Hash
        }).ToList();

        return await CsvAsync("Default notices", "default-notices", purpose, Range(from, to), [
            "NoticeId", "LoanNumber", "CreatedAt", "CreatedBy", "Method", "Address", "ProofOfDelivery", "DeliveredOn", "TrackingReference",
            "PostalConfirmation", "RecipientName", "CourtesyEmailAt", "Response", "ResponseOn", "DocumentHash"], rows, ct);
    }

    // ---- The loan file: one indexed package with a hash for every section ----

    public async Task<ServiceResult<ExportFile>> LoanFileAsync(int loanId, string? purpose, CancellationToken ct)
    {
        if (PurposeError(purpose) is { } error) return ServiceResult<ExportFile>.Fail(error, 422);

        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<ExportFile>.Fail("Loan does not exist.", 404);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == loan.CustomerId, ct);
        var appId = loan.LoanApplicationId;
        var customerId = loan.CustomerId;

        var sections = new List<(string Name, object Data, int Count)>();
        void Add<T>(string name, IReadOnlyCollection<T> data) => sections.Add((name, data, data.Count));
        void AddOne(string name, object data) => sections.Add((name, data, 1));

        AddOne("loan", loan);
        AddOne("customer", new
        {
            customer.Id, customer.FirstName, customer.LastName, NationalIdNumber = Mask(customer.NationalIdNumber), customer.DateOfBirth,
            customer.Email, customer.Phone, customer.AddressLine1, customer.AddressLine2, customer.City, customer.PostalCode,
            customer.PreferredLanguage, customer.PreferredDelivery
        });
        AddOne("application", await db.LoanApplications.AsNoTracking().FirstAsync(a => a.Id == appId, ct));
        Add("documents", await db.CustomerDocuments.AsNoTracking().Where(d => d.CustomerId == customerId).OrderBy(d => d.Id).ToListAsync(ct));
        Add("identityVerifications", await db.IdentityVerifications.AsNoTracking().Where(v => v.CustomerId == customerId).OrderBy(v => v.Id).ToListAsync(ct));
        Add("assessments", await db.AffordabilityAssessments.AsNoTracking().Where(a => a.LoanApplicationId == appId).OrderBy(a => a.Id).ToListAsync(ct));
        Add("decisions", await db.DecisionRecords.AsNoTracking().Where(d => d.LoanApplicationId == appId).OrderBy(d => d.Id).ToListAsync(ct));
        Add("reasonRequests", await db.ReasonRequests.AsNoTracking().Where(r => r.LoanApplicationId == appId).OrderBy(r => r.Id).ToListAsync(ct));
        var quotations = await db.Quotations.AsNoTracking().Where(q => q.LoanApplicationId == appId).OrderBy(q => q.Id).ToListAsync(ct);
        Add("quotations", quotations);
        Add("understandingChecks", await db.UnderstandingChecks.AsNoTracking().Where(u => u.LoanApplicationId == appId).OrderBy(u => u.Id).ToListAsync(ct));
        Add("agreements", await db.CreditAgreements.AsNoTracking().Where(a => a.LoanApplicationId == appId).OrderBy(a => a.Id).ToListAsync(ct));
        Add("insurance", quotations.Where(q => q.Insurance != InsuranceCover.None)
            .Select(q => new { q.QuotationNumber, q.Insurance, q.InsurancePremiumPerMonth, q.AcceptedAt }).ToList());
        Add("schedule", await db.RepaymentSchedules.AsNoTracking().Where(s => s.LoanId == loanId).OrderBy(s => s.InstallmentNumber).ToListAsync(ct));
        Add("termVersions", await db.LoanTermVersions.AsNoTracking().Where(v => v.LoanId == loanId).OrderBy(v => v.Id).ToListAsync(ct));
        Add("payments", await db.Payments.AsNoTracking().Where(p => p.LoanId == loanId).OrderBy(p => p.Id).ToListAsync(ct));
        Add("ledger", await db.LedgerEntries.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).ToListAsync(ct));
        Add("statements", await db.Statements.AsNoTracking().Where(s => s.LoanId == loanId).OrderBy(s => s.Id).ToListAsync(ct));
        Add("balanceRequests", await db.BalanceRequests.AsNoTracking().Where(r => r.LoanId == loanId).OrderBy(r => r.Id).ToListAsync(ct));
        Add("settlementQuotes", await db.SettlementQuotes.AsNoTracking().Where(q => q.LoanId == loanId).OrderBy(q => q.Id).ToListAsync(ct));
        Add("defaultEpisodes", await db.DefaultEpisodes.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).ToListAsync(ct));
        Add("defaultNotices", await db.DefaultNotices.AsNoTracking().Where(n => n.LoanId == loanId).OrderBy(n => n.Id).ToListAsync(ct));
        Add("noticeAddresses", await db.NoticeAddresses.AsNoTracking().Where(a => a.CustomerId == customerId).OrderBy(a => a.Id).ToListAsync(ct));
        Add("deliveries", await db.DeliveryRecords.AsNoTracking().Where(d => d.CustomerId == customerId).OrderBy(d => d.Id).ToListAsync(ct));
        Add("collectionActivities", await db.CollectionActivities.AsNoTracking().Where(a => a.LoanId == loanId).OrderBy(a => a.Id).ToListAsync(ct));
        Add("communicationsSent", await db.CommunicationSends.AsNoTracking().Where(s => s.CustomerId == customerId).OrderBy(s => s.Id).ToListAsync(ct));
        Add("marketingChoices", await db.MarketingPreferences.AsNoTracking().Where(m => m.CustomerId == customerId).OrderBy(m => m.Id).ToListAsync(ct));
        Add("paymentAuthorisations", await db.PaymentAuthorisations.AsNoTracking().Where(a => a.LoanId == loanId).OrderBy(a => a.Id).ToListAsync(ct));
        Add("collectionItems", await db.CollectionItems.AsNoTracking().Where(c => c.LoanId == loanId).OrderBy(c => c.Id).ToListAsync(ct));
        Add("adverseActions", await db.AdverseActionRequests.AsNoTracking().Where(a => a.LoanId == loanId).OrderBy(a => a.Id).ToListAsync(ct));
        Add("changeRequests", await db.ChangeRequests.AsNoTracking().Where(c => c.LoanId == loanId).OrderBy(c => c.Id).ToListAsync(ct));
        Add("disputes", await db.Disputes.AsNoTracking().Where(d => d.LoanId == loanId).OrderBy(d => d.Id).ToListAsync(ct));
        Add("complaints", (await db.Complaints.AsNoTracking().Where(c => c.CustomerId == customerId).OrderBy(c => c.Id).ToListAsync(ct))
            .Where(c => LoanIds(c.LoanIdsJson).Contains(loanId) || LoanIds(c.LoanIdsJson).Count == 0).ToList());
        Add("enforcement", await db.EnforcementRecords.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).ToListAsync(ct));
        Add("debtReview", await db.DebtReviewCases.AsNoTracking().Where(c => c.CustomerId == customerId).OrderBy(c => c.Id).ToListAsync(ct));
        Add("legalOrders", await db.LegalOrders.AsNoTracking().Where(o => o.LoanId == loanId).OrderBy(o => o.Id).ToListAsync(ct));
        Add("stateHistory", await db.LoanStateChanges.AsNoTracking().Where(s => s.LoanId == loanId).OrderBy(s => s.Id).ToListAsync(ct));
        Add("bureauEvents", await db.BureauEvents.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).ToListAsync(ct));
        Add("bureauChallenges", await db.BureauChallenges.AsNoTracking().Where(c => c.LoanId == loanId).OrderBy(c => c.Id).ToListAsync(ct));
        Add("audit", await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "Loan" && a.EntityId == loanId).OrderBy(a => a.Id).ToListAsync(ct));

        var texts = new Dictionary<string, string>();
        var index = new List<LoanFileIndexEntry>();
        foreach (var (name, data, count) in sections)
        {
            var text = JsonSerializer.Serialize(data, Json);
            texts[name] = text;
            index.Add(new LoanFileIndexEntry(name, count, Hashing.Sha(text)));
        }
        var packageHash = Hashing.Sha(string.Join("|", index.Select(i => $"{i.Section}:{i.Sha256}")));

        var sb = new StringBuilder();
        sb.Append("{\"loanNumber\":").Append(JsonSerializer.Serialize(loan.LoanNumber))
          .Append(",\"generatedAt\":").Append(JsonSerializer.Serialize(DateTime.UtcNow, Json))
          .Append(",\"generatedBy\":").Append(JsonSerializer.Serialize(user.Username))
          .Append(",\"purpose\":").Append(JsonSerializer.Serialize(ExportPurposes.Normalise(purpose)))
          .Append(",\"howToVerify\":").Append(JsonSerializer.Serialize("Each section's sha256 is the SHA-256 (uppercase hex) of that section's compact JSON text as it appears below. packageSha256 is the SHA-256 of the lines 'section:sha256' joined with '|' in index order."))
          .Append(",\"packageSha256\":").Append(JsonSerializer.Serialize(packageHash))
          .Append(",\"index\":").Append(JsonSerializer.Serialize(index, Json))
          .Append(",\"sections\":{");
        sb.Append(string.Join(",", index.Select(i => $"{JsonSerializer.Serialize(i.Section)}:{texts[i.Section]}")));
        sb.Append("}}");

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        db.AuditRead("Loan", loanId, $"Loan file export. Purpose: {ExportPurposes.Normalise(purpose)}");
        await RegisterAsync("Loan file", purpose!, $"Loan {loan.LoanNumber}", index.Sum(i => i.Records), bytes, ct);

        return ServiceResult<ExportFile>.Success(new ExportFile($"loan-file-{loan.LoanNumber}-{DateTime.UtcNow:yyyyMMdd-HHmm}.json", "application/json", bytes,
            index.Sum(i => i.Records), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))));
    }

    private static string Mask(string id) => id.Length > 4 ? new string('*', id.Length - 4) + id[^4..] : "****";

    private static List<int> LoanIds(string json)
    {
        try { return JsonSerializer.Deserialize<List<int>>(json) ?? []; }
        catch (JsonException) { return []; }
    }
}
