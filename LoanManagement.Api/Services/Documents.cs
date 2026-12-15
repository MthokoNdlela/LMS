using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Services;

// One JSON format for every evidence snapshot (inputs, rule results, schedules), so it can be read back later.
public static class EvidenceJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Read<T>(string? json) =>
        string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json, Options);
}

public class CompanyOptions
{
    public const string Section = "Company";

    public string Name { get; set; } = string.Empty;
    public string RegisteredAddress { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
}

public class DocumentFieldMissingException(IReadOnlyList<string> fields)
    : InvalidOperationException($"The document cannot be generated because these fields are empty: {string.Join(", ", fields)}.")
{
    public IReadOnlyList<string> Fields { get; } = fields;
}

public record GeneratedDocument(string Text, string Hash, string TemplateVersion);

// Generates the pre-agreement statement and quotation (Form 20 content) and the agreement (Form 20.2 content)
// from a quotation snapshot. The templates are drafts until the compliance officer approves them against the
// gazetted forms (the "documents.templates_approved" parameter keeps production lending blocked until then).
// Generation fails when a mandatory merge field is empty, so a document can never go out without the lender's
// name, registration number, rates, fees, schedule or total cost.
public static class DocumentGenerator
{
    public const string QuotationTemplate = "FORM20-DRAFT-1";
    public const string AgreementTemplate = "FORM20.2-DRAFT-1";
    public static readonly string[] SupportedLanguages = ["en"];

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static GeneratedDocument Quotation(
        Quotation q, Customer customer, CompanyOptions company, string? registrationNumber, bool isTest, bool enforceRegistration)
    {
        var fields = CommonFields(q, customer, company, registrationNumber, enforceRegistration);
        var missing = Missing(fields);
        if (missing.Count > 0) throw new DocumentFieldMissingException(missing);

        var sb = new StringBuilder();
        if (isTest) sb.AppendLine("*** TEST DOCUMENT: NOT A REAL QUOTATION ***").AppendLine();
        sb.AppendLine("PRE-AGREEMENT STATEMENT AND QUOTATION (small agreement)");
        sb.AppendLine($"Quotation number: {q.QuotationNumber}");
        AppendParties(sb, fields);
        AppendCosts(sb, q);
        sb.AppendLine().AppendLine("VALIDITY");
        sb.AppendLine($"This quotation was presented on {q.PresentedAt:yyyy-MM-dd} and is valid until {q.ExpiresOn:yyyy-MM-dd} (five business days). " +
                      "During this time the interest rate and credit costs will not increase, subject to the affordability assessment.");
        AppendRights(sb);
        return Finish(sb, QuotationTemplate, isTest);
    }

    public static GeneratedDocument Agreement(
        Quotation q, Customer customer, CompanyOptions company, string? registrationNumber, bool isTest, bool enforceRegistration,
        string agreementNumber)
    {
        var fields = CommonFields(q, customer, company, registrationNumber, enforceRegistration);
        var missing = Missing(fields);
        if (missing.Count > 0) throw new DocumentFieldMissingException(missing);

        var sb = new StringBuilder();
        if (isTest) sb.AppendLine("*** TEST DOCUMENT: NOT A BINDING AGREEMENT ***").AppendLine();
        sb.AppendLine("CREDIT AGREEMENT (small agreement, short term credit transaction)");
        sb.AppendLine($"Agreement number: {agreementNumber}");
        sb.AppendLine($"Based on quotation: {q.QuotationNumber}");
        AppendParties(sb, fields);
        AppendCosts(sb, q);
        sb.AppendLine().AppendLine("HOW YOU REPAY");
        sb.AppendLine("You repay the amounts in the schedule above on the dates shown. You may pay early or settle the loan at any time.");
        AppendRights(sb);
        sb.AppendLine().AppendLine("A copy of this agreement is given to you free of charge.");
        return Finish(sb, AgreementTemplate, isTest);
    }

    private static Dictionary<string, string?> CommonFields(
        Quotation q, Customer c, CompanyOptions company, string? registrationNumber, bool enforceRegistration)
    {
        var fields = new Dictionary<string, string?>
        {
            ["Lender name"] = company.Name,
            ["Lender address"] = company.RegisteredAddress,
            ["Consumer name"] = $"{c.FirstName} {c.LastName}".Trim(),
            ["Consumer identity number"] = c.NationalIdNumber,
            ["Interest rate"] = q.MonthlyRatePercent.ToString("0.##"),
            ["Instalment schedule"] = q.ScheduleJson is { Length: > 2 } ? "yes" : null,
            ["Total cost of credit"] = q.TotalCostOfCredit.ToString("0.00")
        };
        if (enforceRegistration) fields["NCR registration number"] = registrationNumber;
        return fields;
    }

    private static List<string> Missing(Dictionary<string, string?> fields) =>
        fields.Where(f => string.IsNullOrWhiteSpace(f.Value)).Select(f => f.Key).ToList();

    private static void AppendParties(StringBuilder sb, Dictionary<string, string?> f)
    {
        sb.AppendLine().AppendLine("CREDIT PROVIDER");
        sb.AppendLine($"Name: {f["Lender name"]}");
        sb.AppendLine($"Address: {f["Lender address"]}");
        sb.AppendLine(f.TryGetValue("NCR registration number", out var number)
            ? $"Registered credit provider, NCR registration number: {number}"
            : "Registration status: not yet registered (test mode)");
        sb.AppendLine().AppendLine("CONSUMER");
        sb.AppendLine($"Name: {f["Consumer name"]}");
        sb.AppendLine($"Identity number: {f["Consumer identity number"]}");
    }

    private static void AppendCosts(StringBuilder sb, Quotation q)
    {
        var lines = EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? [];
        sb.AppendLine().AppendLine("THE LOAN");
        sb.AppendLine($"Principal debt (amount you receive): R{q.Principal:0.00}");
        sb.AppendLine($"Number of monthly payments: {q.TermMonths}");
        sb.AppendLine($"Interest rate: {q.MonthlyRatePercent:0.##}% per month ({(q.IsFirstLoanOfYear ? "first" : "later")} short term loan this calendar year)");
        sb.AppendLine().AppendLine("WHAT THE LOAN COSTS");
        sb.AppendLine($"Interest: R{q.TotalInterest:0.00}");
        sb.AppendLine($"Initiation fee: R{q.InitiationFee:0.00}");
        sb.AppendLine($"Service fee: R{q.ServiceFeePerMonth:0.00} a month");
        if (q.Insurance != InsuranceCover.None)
            sb.AppendLine($"Credit life insurance ({(q.Insurance == InsuranceCover.LifeAndDisability ? "with temporary disability cover" : "life cover")}): R{q.InsurancePremiumPerMonth:0.00} a month");
        if (q.VatOnFees > 0m) sb.AppendLine($"VAT on fees: R{q.VatOnFees:0.00}");
        sb.AppendLine($"Total cost of credit: R{q.TotalCostOfCredit:0.00}");
        sb.AppendLine($"Total you repay: R{q.TotalRepayable:0.00}");
        sb.AppendLine().AppendLine("REPAYMENT SCHEDULE");
        foreach (var l in lines)
            sb.AppendLine($"{l.Number}. {l.DueDate:yyyy-MM-dd}: R{l.Total:0.00} (loan {l.Principal:0.00}, interest {l.Interest:0.00}, fees {l.Fees:0.00})");
        sb.AppendLine().AppendLine("IF YOU MISS A PAYMENT");
        sb.AppendLine("You will be in default. We may send you a notice, and only the charges the National Credit Act allows can be added. " +
                      "Charges that build up while you are in default can never be more than the unpaid loan amount when you went into default.");
    }

    private static void AppendRights(StringBuilder sb)
    {
        sb.AppendLine().AppendLine("YOUR RIGHTS");
        sb.AppendLine("You may ask for a statement of your account, a balance, and a settlement quotation. You may pay the loan early. " +
                      "You may refuse credit life insurance from us, or use your own policy. If you have a complaint you may contact the National Credit Regulator.");
    }

    private static GeneratedDocument Finish(StringBuilder sb, string template, bool isTest)
    {
        var text = sb.ToString().TrimEnd();
        if (isTest) text += "\n\n*** TEST ***";
        return new GeneratedDocument(text, Hash(text), template);
    }
}

public record SignatureRequest(string DocumentHash, string SignerName, string SignerReference, string? IpAddress, string? Device);

public record SignatureOutcome(bool Success, string Reference, DateTime SignedAt, string? Error);

// Requirement 5.4: remote signing goes through an advanced electronic signature provider. A tick box or typed
// name is never enough for the agreement.
public interface IESignatureProvider
{
    string Name { get; }
    bool IsMock { get; }
    Task<SignatureOutcome> SignAsync(SignatureRequest request, CancellationToken ct);
}

public class MockESignatureProvider : IESignatureProvider
{
    public string Name => "Mock advanced electronic signature";
    public bool IsMock => true;

    public Task<SignatureOutcome> SignAsync(SignatureRequest request, CancellationToken ct) =>
        Task.FromResult(new SignatureOutcome(true, $"MOCK-{Guid.NewGuid():N}"[..21], DateTime.UtcNow, null));
}
