using System.Globalization;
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

// The credit bureau named in a refusal letter when the decision used an adverse bureau result.
public class BureauOptions
{
    public const string Section = "Bureau";

    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Contact { get; set; } = string.Empty;
}

public class DocumentFieldMissingException(IReadOnlyList<string> fields)
    : InvalidOperationException($"The document cannot be generated because these fields are empty: {string.Join(", ", fields)}.")
{
    public IReadOnlyList<string> Fields { get; } = fields;
}

public record GeneratedDocument(string Text, string Hash, string TemplateVersion);

// Builds the merge values for a document and renders it from a versioned template. Generation fails when a required
// field is empty, so a document can never go out without the lender's name, registration number, rates, fees,
// schedule, total cost or the consumer's rights. Draft templates are only used in sandbox mode and are watermarked TEST.
public static class DocumentGenerator
{
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public const string Rights =
        "You may ask for a statement of your account, a balance, and a settlement quotation. You may pay the loan early. " +
        "You may refuse credit life insurance from us, or use your own policy. If you have a complaint you may contact the National Credit Regulator.";

    public const string DefaultText =
        "You will be in default. We may send you a notice, and only the charges the National Credit Act allows can be added. " +
        "Charges that build up while you are in default can never be more than the unpaid loan amount when you went into default.";

    public static GeneratedDocument Quotation(
        Quotation q, Customer customer, CompanyOptions company, string? registrationNumber, bool isTest, bool enforceRegistration,
        DocumentTemplate template)
    {
        var values = CreditFields(q, customer, company, registrationNumber, enforceRegistration);
        values["QuotationNumber"] = q.QuotationNumber;
        values["ValidUntil"] = q.ExpiresOn.ToString("yyyy-MM-dd");
        values["PresentedOn"] = q.PresentedAt.ToString("yyyy-MM-dd");
        return Finish(TemplateType.Quotation, template, values, isTest, "*** TEST DOCUMENT: NOT A REAL QUOTATION ***");
    }

    public static GeneratedDocument Agreement(
        Quotation q, Customer customer, CompanyOptions company, string? registrationNumber, bool isTest, bool enforceRegistration,
        string agreementNumber, DocumentTemplate template)
    {
        var values = CreditFields(q, customer, company, registrationNumber, enforceRegistration);
        values["AgreementNumber"] = agreementNumber;
        values["QuotationNumber"] = q.QuotationNumber;
        return Finish(TemplateType.Agreement, template, values, isTest, "*** TEST DOCUMENT: NOT A BINDING AGREEMENT ***");
    }

    public static GeneratedDocument ReasonLetter(
        LoanApplication app, Customer customer, CompanyOptions company, BureauOptions bureau, string? registrationNumber,
        bool isTest, bool enforceRegistration, string code, string language, DocumentTemplate template)
    {
        var reason = ReasonCatalogue.Find(code);
        var values = new Dictionary<string, string?>
        {
            ["LenderName"] = company.Name,
            ["LenderAddress"] = company.RegisteredAddress,
            ["RegistrationLine"] = RegistrationLine(registrationNumber, enforceRegistration),
            ["ConsumerName"] = $"{customer.FirstName} {customer.LastName}".Trim(),
            ["ApplicationNumber"] = app.ApplicationNumber,
            ["DecisionDate"] = app.DecidedAt is { } d ? $"Date of decision: {d:yyyy-MM-dd}" : string.Empty,
            ["ReasonText"] = ReasonCatalogue.Plain(code, language),
            ["RightsBlock"] = "If you disagree with this decision you may ask us to look at it again, or contact the National Credit Regulator.",
            // The bureau must be named when the decision relied on an adverse bureau result.
            ["BureauBlock"] = reason?.UsesBureau == true
                ? $"This decision used a report from a credit bureau. Bureau: {bureau.Name}. Address: {bureau.Address}. Contact: {bureau.Contact}."
                : string.Empty
        };
        if (reason?.UsesBureau == true && string.IsNullOrWhiteSpace(bureau.Name))
            throw new DocumentFieldMissingException(["BureauName"]);
        return Finish(TemplateType.ReasonLetter, template, values, isTest, "*** TEST LETTER ***");
    }

    private static Dictionary<string, string?> CreditFields(
        Quotation q, Customer c, CompanyOptions company, string? registrationNumber, bool enforceRegistration)
    {
        var lines = EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? [];
        var cost = new StringBuilder();
        cost.AppendLine(CultureInfo.InvariantCulture, $"Interest: R{q.TotalInterest:0.00}");
        cost.AppendLine(CultureInfo.InvariantCulture, $"Initiation fee: R{q.InitiationFee:0.00}");
        cost.AppendLine(CultureInfo.InvariantCulture, $"Service fee: R{q.ServiceFeePerMonth:0.00} a month");
        if (q.Insurance != InsuranceCover.None)
            cost.AppendLine(CultureInfo.InvariantCulture, $"Credit life insurance ({(q.Insurance == InsuranceCover.LifeAndDisability ? "with temporary disability cover" : "life cover")}): R{q.InsurancePremiumPerMonth:0.00} a month");
        if (q.VatOnFees > 0m) cost.AppendLine(CultureInfo.InvariantCulture, $"VAT on fees: R{q.VatOnFees:0.00}");

        var schedule = new StringBuilder();
        foreach (var l in lines)
            schedule.AppendLine(CultureInfo.InvariantCulture, $"{l.Number}. {l.DueDate:yyyy-MM-dd}: R{l.Total:0.00} (loan {l.Principal:0.00}, interest {l.Interest:0.00}, fees {l.Fees:0.00})");

        var settlement = q.ReplacedLoanId is null
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"This loan replaces an earlier loan. Settlement of the earlier loan: R{q.SettlementValue:0.00}. Money you receive after settlement: R{q.NetProceeds:0.00}. No initiation fee is charged on a replacement loan.");

        return new Dictionary<string, string?>
        {
            ["LenderName"] = company.Name,
            ["LenderAddress"] = company.RegisteredAddress,
            ["RegistrationLine"] = RegistrationLine(registrationNumber, enforceRegistration),
            ["ConsumerName"] = $"{c.FirstName} {c.LastName}".Trim(),
            ["ConsumerId"] = c.NationalIdNumber,
            ["Principal"] = q.Principal.ToString("0.00", CultureInfo.InvariantCulture),
            ["Term"] = q.TermMonths.ToString(CultureInfo.InvariantCulture),
            ["RateLine"] = string.Create(CultureInfo.InvariantCulture, $"Interest rate: {q.MonthlyRatePercent:0.##}% per month ({(q.IsFirstLoanOfYear ? "first" : "later")} short term loan this calendar year)"),
            ["CostBlock"] = cost.ToString().TrimEnd(),
            ["ScheduleBlock"] = lines.Count == 0 ? null : schedule.ToString().TrimEnd(),
            ["TotalCost"] = q.TotalCostOfCredit.ToString("0.00", CultureInfo.InvariantCulture),
            ["TotalRepayable"] = q.TotalRepayable.ToString("0.00", CultureInfo.InvariantCulture),
            ["DefaultBlock"] = DefaultText,
            ["RightsBlock"] = Rights,
            ["SettlementBlock"] = settlement
        };
    }

    private static string? RegistrationLine(string? registrationNumber, bool enforceRegistration) =>
        !string.IsNullOrWhiteSpace(registrationNumber)
            ? $"Registered credit provider, NCR registration number: {registrationNumber}"
            : enforceRegistration ? null : "Registration status: not yet registered (test mode)";

    private static GeneratedDocument Finish(
        TemplateType type, DocumentTemplate template, Dictionary<string, string?> values, bool isTest, string banner)
    {
        var text = TemplateEngine.Render(type, template.Body, values).TrimEnd();
        // Collapse the blank line left by an optional field that had no value.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(\r?\n){3,}", "\n\n");
        if (isTest) text = $"{banner}\n\n{text}\n\n*** TEST ***";
        return new GeneratedDocument(text, Hash(text), $"{template.Name} v{template.Version} ({template.Status})");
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
