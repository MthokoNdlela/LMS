using System.Text.RegularExpressions;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// The merge fields a template may use (requirements 5.2 and 5.3). A template may only contain these, and every
// required field must appear, so a document can never leave out the lender's name, registration, rate, fees,
// schedule, total cost or the consumer's rights, and staff cannot add free text to one agreement.
public static class TemplateFields
{
    private static readonly string[] Shared =
        ["LenderName", "LenderAddress", "RegistrationLine", "ConsumerName"];

    private static readonly string[] CreditDocument =
    [
        .. Shared, "ConsumerId", "Principal", "Term", "RateLine", "CostBlock", "ScheduleBlock", "TotalCost", "TotalRepayable",
        "DefaultBlock", "RightsBlock"
    ];

    public static readonly IReadOnlyDictionary<TemplateType, string[]> Required = new Dictionary<TemplateType, string[]>
    {
        [TemplateType.Quotation] = [.. CreditDocument, "QuotationNumber", "ValidUntil"],
        [TemplateType.Agreement] = [.. CreditDocument, "AgreementNumber", "QuotationNumber"],
        [TemplateType.ReasonLetter] = [.. Shared, "ApplicationNumber", "ReasonText"],
        [TemplateType.PaymentReminder] = ["LenderName", "ConsumerName", "LoanNumber", "DueDate", "Amount"],
        [TemplateType.ArrearsMessage] = ["LenderName", "ConsumerName", "LoanNumber", "ArrearsAmount", "DaysOverdue"]
    };

    public static readonly IReadOnlyDictionary<TemplateType, string[]> Optional = new Dictionary<TemplateType, string[]>
    {
        [TemplateType.Quotation] = ["SettlementBlock", "PresentedOn"],
        [TemplateType.Agreement] = ["SettlementBlock"],
        [TemplateType.ReasonLetter] = ["BureauBlock", "DecisionDate", "RightsBlock"],
        [TemplateType.PaymentReminder] = [],
        [TemplateType.ArrearsMessage] = []
    };

    public static IEnumerable<string> Allowed(TemplateType type) => Required[type].Concat(Optional[type]);
}

public static partial class TemplateEngine
{
    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex Placeholder();

    public static List<string> Placeholders(string body) =>
        Placeholder().Matches(body).Select(m => m.Groups[1].Value).Distinct().ToList();

    // Returns the problems that stop a body from being a valid template of this type.
    public static List<string> Validate(TemplateType type, string body)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(body)) return ["The template text is empty."];

        var used = Placeholders(body);
        var allowed = TemplateFields.Allowed(type).ToHashSet();
        problems.AddRange(used.Where(u => !allowed.Contains(u)).Select(u => $"'{{{{{u}}}}}' is not a merge field for this template."));
        problems.AddRange(TemplateFields.Required[type].Where(r => !used.Contains(r)).Select(r => $"The required merge field '{{{{{r}}}}}' is missing."));
        return problems;
    }

    // Replaces every merge field. A required field with no value stops the document being generated.
    public static string Render(TemplateType type, string body, IReadOnlyDictionary<string, string?> values)
    {
        var missing = TemplateFields.Required[type].Where(r => string.IsNullOrWhiteSpace(values.GetValueOrDefault(r))).ToList();
        if (missing.Count > 0) throw new DocumentFieldMissingException(missing);

        return Placeholder().Replace(body, m => values.GetValueOrDefault(m.Groups[1].Value) ?? string.Empty);
    }
}

public static class PlainLanguage
{
    // The reviewer ticks each item before a template can be approved; the answers are kept as evidence.
    public static readonly string[] Checklist =
    [
        "Sentences are short and use everyday words",
        "Each fee, rate and total is shown in rand and in its own line",
        "No legal jargon is used without a plain explanation",
        "An ordinary reader with little credit experience could follow it without undue effort",
        "The consumer's rights are stated clearly"
    ];
}

public static class DefaultTemplates
{
    public static readonly string Quotation = """
        PRE-AGREEMENT STATEMENT AND QUOTATION (small agreement)
        Quotation number: {{QuotationNumber}}

        CREDIT PROVIDER
        Name: {{LenderName}}
        Address: {{LenderAddress}}
        {{RegistrationLine}}

        CONSUMER
        Name: {{ConsumerName}}
        Identity number: {{ConsumerId}}

        THE LOAN
        Principal debt (amount you receive): R{{Principal}}
        Number of monthly payments: {{Term}}
        {{RateLine}}
        {{SettlementBlock}}
        WHAT THE LOAN COSTS
        {{CostBlock}}
        Total cost of credit: R{{TotalCost}}
        Total you repay: R{{TotalRepayable}}

        REPAYMENT SCHEDULE
        {{ScheduleBlock}}

        IF YOU MISS A PAYMENT
        {{DefaultBlock}}

        VALIDITY
        This quotation is valid until {{ValidUntil}} (five business days). During this time the interest rate and credit costs will not increase, subject to the affordability assessment.

        YOUR RIGHTS
        {{RightsBlock}}
        """;

    public static readonly string Agreement = """
        CREDIT AGREEMENT (small agreement, short term credit transaction)
        Agreement number: {{AgreementNumber}}
        Based on quotation: {{QuotationNumber}}

        CREDIT PROVIDER
        Name: {{LenderName}}
        Address: {{LenderAddress}}
        {{RegistrationLine}}

        CONSUMER
        Name: {{ConsumerName}}
        Identity number: {{ConsumerId}}

        THE LOAN
        Principal debt (amount you receive): R{{Principal}}
        Number of monthly payments: {{Term}}
        {{RateLine}}
        {{SettlementBlock}}
        WHAT THE LOAN COSTS
        {{CostBlock}}
        Total cost of credit: R{{TotalCost}}
        Total you repay: R{{TotalRepayable}}

        HOW YOU REPAY
        You repay the amounts in the schedule below on the dates shown. You may pay early or settle the loan at any time.
        {{ScheduleBlock}}

        IF YOU MISS A PAYMENT
        {{DefaultBlock}}

        YOUR RIGHTS
        {{RightsBlock}}

        A copy of this agreement is given to you free of charge.
        """;

    public static readonly string ReasonLetter = """
        REASONS FOR OUR DECISION

        {{LenderName}}
        {{LenderAddress}}
        {{RegistrationLine}}

        To: {{ConsumerName}}
        Application: {{ApplicationNumber}}
        {{DecisionDate}}

        You asked us for the main reason why we did not offer you the loan you applied for. The main reason is:

        {{ReasonText}}

        {{BureauBlock}}
        {{RightsBlock}}
        """;

    public static readonly string PaymentReminder = """
        Hello {{ConsumerName}},

        This is a friendly reminder from {{LenderName}}. Your instalment of R{{Amount}} for loan {{LoanNumber}} is due on {{DueDate}}.

        You can pay at any time on our website by instant EFT or card. There is no extra cost. If you have already paid, thank you, and please ignore this message.

        If you may find it hard to pay, please get in touch with us before the due date. We would like to talk about your options.
        """;

    public static readonly string ArrearsMessage = """
        Hello {{ConsumerName}},

        We are writing from {{LenderName}} about loan {{LoanNumber}}. Our records show that R{{ArrearsAmount}} is overdue. The oldest unpaid instalment was due {{DaysOverdue}} days ago.

        You can pay any amount at any time on our website. There is no extra cost. If you have already paid, thank you, and please ignore this message.

        If you are having trouble paying, please get in touch with us. We would like to help you find a plan that works for you. You may also ask us for a statement of your account, and tell us about any entry you think is wrong.
        """;

    public static string For(TemplateType type) => type switch
    {
        TemplateType.Quotation => Quotation,
        TemplateType.Agreement => Agreement,
        TemplateType.PaymentReminder => PaymentReminder,
        TemplateType.ArrearsMessage => ArrearsMessage,
        _ => ReasonLetter
    };
}

public interface ITemplates
{
    // In production only an approved template that is in effect may be used. In sandbox mode the latest version is
    // accepted so the flow can be tried before the compliance officer has approved anything.
    Task<DocumentTemplate?> ResolveAsync(TemplateType type, string language, bool production, CancellationToken ct);
}

public class Templates(AppDbContext db) : ITemplates
{
    public async Task<DocumentTemplate?> ResolveAsync(TemplateType type, string language, bool production, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var query = db.DocumentTemplates.AsNoTracking().Where(t => t.Type == type && t.Language == language);
        query = production
            ? query.Where(t => t.Status == TemplateStatus.Approved && t.EffectiveFrom != null && t.EffectiveFrom <= today)
            : query.Where(t => t.Status != TemplateStatus.Retired);
        return await query.OrderByDescending(t => t.Status == TemplateStatus.Approved).ThenByDescending(t => t.Version).FirstOrDefaultAsync(ct);
    }
}
