using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

// Pure rules for the consumer's online journey (requirements 10.3 to 10.7). The server enforces each of them;
// the browser only mirrors them to help the consumer.

public static class JourneyWording
{
    public const string DeclarationVersion = "WEB-DECL-1.0";
    public const string InsuranceVersion = "WEB-INS-1.0";

    public const string Adult = "I am 18 years old or older, and I am able to make decisions about my own money and to sign a loan agreement.";
    public const string CourtOrder = "Has a court made an order that stops you from taking credit, or that puts your money under someone else's control?";
    public const string DebtReview = "Are you under debt review, or have you applied for debt review?";
    public const string Truth = "Everything I have told you is true and complete. I know that giving false information can have legal consequences.";
}

public static class ApplicationLimits
{
    public static string? Check(decimal amount, int termMonths, decimal maxPrincipal, int maxTermMonths, decimal minAmount, int minTermMonths)
    {
        if (amount > maxPrincipal)
            return string.Create(CultureInfo.InvariantCulture, $"You can borrow at most R{maxPrincipal:0.00} with us. Please choose a smaller amount.");
        if (termMonths > maxTermMonths)
            return $"You can repay over at most {maxTermMonths} months with us. Please choose a shorter time.";
        if (amount < minAmount)
            return string.Create(CultureInfo.InvariantCulture, $"The smallest loan we offer is R{minAmount:0.00}.");
        if (termMonths < minTermMonths) return $"The shortest time we offer is {minTermMonths} month{(minTermMonths == 1 ? "" : "s")}.";
        return null;
    }
}

public static class ApplicationCaps
{
    // A draft is not an open application: only one is kept per person and resumed, and it can never carry a fee.
    public static bool IsOpen(ApplicationStatus status, bool hasLoan) =>
        !hasLoan && status is ApplicationStatus.Submitted or ApplicationStatus.UnderReview or ApplicationStatus.Approved;

    public static string? Check(int openCount, int maxOpen) =>
        openCount >= maxOpen
            ? maxOpen == 1
                ? "You already have an application in progress. Finish it, or withdraw it, before you start another one."
                : $"You already have {openCount} applications in progress. Finish or withdraw one before you start another."
            : null;
}

public static class ReapplicationRule
{
    public static string? Check(DateTime? lastDeclinedAt, int waitDays, DateTime now, bool waived)
    {
        if (lastDeclinedAt is null || waived || waitDays <= 0) return null;
        var until = lastDeclinedAt.Value.AddDays(waitDays);
        return until > now
            ? $"You can apply again from {until:yyyy-MM-dd}. If you think this is wrong, please contact us."
            : null;
    }
}

public enum ApplicationState
{
    Draft = 1,
    Received = 2,
    BeingAssessed = 3,
    Referred = 4,
    Approved = 5,
    OfferedLowerAmount = 6,
    Declined = 7,
    Expired = 8,
    Withdrawn = 9,
    Signed = 10
}

public record StateInput(
    ApplicationStatus Status, bool HasLoan, bool LatestDecisionApproved, bool AssessmentCompleted, bool PendingOffer, bool QuotationExpired);

public static class ApplicationStates
{
    // The page may say "approved" only when the latest decision record is an approval and an assessment is on file.
    public static ApplicationState Derive(StateInput i)
    {
        if (i.Status == ApplicationStatus.Withdrawn) return ApplicationState.Withdrawn;
        if (i.HasLoan) return ApplicationState.Signed;
        return i.Status switch
        {
            ApplicationStatus.Draft => ApplicationState.Draft,
            ApplicationStatus.Submitted => ApplicationState.Received,
            ApplicationStatus.UnderReview => ApplicationState.Referred,
            ApplicationStatus.Declined => i.PendingOffer ? ApplicationState.OfferedLowerAmount : ApplicationState.Declined,
            ApplicationStatus.Approved when !(i.LatestDecisionApproved && i.AssessmentCompleted) => ApplicationState.BeingAssessed,
            ApplicationStatus.Approved => i.QuotationExpired ? ApplicationState.Expired : ApplicationState.Approved,
            _ => ApplicationState.BeingAssessed
        };
    }
}

public static class OutcomeMessages
{
    // Neutral, plain wording. Nothing here describes an application as approved before the decision record says so,
    // and nothing here gives a reason for a decline: the reason is only given in writing, on request.
    public static string For(ApplicationState state, int? responseBusinessDays) => state switch
    {
        ApplicationState.Draft => "Your application is saved but not sent yet. You can carry on where you stopped.",
        ApplicationState.Received => "We have received your application. We are checking it now. This page updates by itself.",
        ApplicationState.BeingAssessed => "We are still checking your application. Please do not make any plans around it yet. This page updates by itself.",
        ApplicationState.Referred => responseBusinessDays is { } d
            ? $"A member of our staff is looking at your application. You should hear from us within {d} business day{(d == 1 ? "" : "s")}."
            : "A member of our staff is looking at your application. We will contact you as soon as we can.",
        ApplicationState.Approved => "We have finished our checks and can offer you a loan. Please read your quotation. Nothing is final until you have read and signed the agreement.",
        ApplicationState.OfferedLowerAmount => "We cannot offer you the full amount you asked for. We can offer you a smaller amount. You can look at it below and say yes or no.",
        ApplicationState.Declined => "We are unable to offer you a loan at this time. You have the right to ask us for the main reason in writing.",
        ApplicationState.Expired => "Your quotation has expired. You can ask for a new one. We will check your details again.",
        ApplicationState.Withdrawn => "You withdrew this application. You can start a new one when you are ready.",
        ApplicationState.Signed => "Your agreement is signed. Your loan is in place.",
        _ => string.Empty
    };
}

public static class LowerOfferCalculator
{
    public const decimal Step = 10m;

    // The largest whole multiple of R10 below the requested amount that is still affordable and at least the product
    // minimum. The test must be monotonic (a bigger loan is never easier to afford), which holds for a loan whose
    // instalment grows with its principal, so a binary search finds the answer.
    public static decimal? Largest(decimal requested, decimal minAmount, Func<decimal, bool> affordable)
    {
        var low = (long)Math.Ceiling(minAmount / Step);
        var high = (long)Math.Floor((requested - Step) / Step);
        if (high < low || !affordable(low * Step)) return null;

        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (affordable(mid * Step)) low = mid; else high = mid - 1;
        }
        return low * Step;
    }

    // With a stress margin the instalment may not be more than the discretionary income divided by (1 + margin).
    public static decimal MaxInstalment(decimal discretionaryIncome, decimal stressMarginPercent) =>
        discretionaryIncome <= 0m ? 0m : Math.Floor(discretionaryIncome / (1m + stressMarginPercent / 100m) * 100m) / 100m;
}

public static class UploadedFiles
{
    public const int MaxBytes = 5 * 1024 * 1024;

    // The file type is read from the first bytes, never from the name or the type the browser claims.
    public static string? Sniff(byte[] c)
    {
        if (c.Length > 4 && c[0] == 0x25 && c[1] == 0x50 && c[2] == 0x44 && c[3] == 0x46 && c[4] == 0x2D) return "application/pdf";
        if (c.Length > 8 && c[0] == 0x89 && c[1] == 0x50 && c[2] == 0x4E && c[3] == 0x47 && c[4] == 0x0D && c[5] == 0x0A && c[6] == 0x1A && c[7] == 0x0A) return "image/png";
        if (c.Length > 3 && c[0] == 0xFF && c[1] == 0xD8 && c[2] == 0xFF) return "image/jpeg";
        return null;
    }

    public static bool ExtensionMatches(string fileName, string contentType)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return contentType switch
        {
            "application/pdf" => ext == ".pdf",
            "image/png" => ext == ".png",
            "image/jpeg" => ext is ".jpg" or ".jpeg",
            _ => false
        };
    }

    // The name is only kept for display: no folders, and no characters that could break a header or a page.
    public static string SafeName(string fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty);
        name = Regex.Replace(name, @"[^\w\.\- ]", "_");
        return name.Length == 0 ? "document" : name.Length > 120 ? name[^120..] : name;
    }
}

public static class QuotationPrice
{
    // Every figure a consumer is quoted. If any one of them changes after issue, the hash no longer matches.
    public static string Hash(Quotation q)
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{q.Principal:0.00}|{q.TermMonths}|{q.MonthlyRatePercent:0.####}|{q.InitiationFee:0.00}|{q.ServiceFeePerMonth:0.00}|{(int)q.Insurance}|{q.InsurancePremiumPerMonth:0.00}|{q.VatOnFees:0.00}|{q.TotalInterest:0.00}|{q.TotalCostOfCredit:0.00}|{q.TotalRepayable:0.00}|{q.FirstInstalment:0.00}|{q.ScheduleJson}");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

public record AgreementSection(string Title, string Body);

public static class AgreementSections
{
    private static readonly Regex Heading = new(@"^[A-Z][A-Z0-9 ,'\-\(\)&]{2,}$", RegexOptions.Compiled);

    // Headings in the approved templates are in capitals on a line of their own. Text before the first heading is
    // the opening section.
    public static List<AgreementSection> Split(string text)
    {
        var sections = new List<AgreementSection>();
        var title = "Agreement";
        var body = new StringBuilder();

        void Flush()
        {
            if (body.ToString().Trim().Length > 0 || sections.Count > 0) sections.Add(new(title, body.ToString().Trim()));
            body.Clear();
        }

        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (Heading.IsMatch(line.Trim()) && !line.StartsWith("***", StringComparison.Ordinal))
            {
                if (body.ToString().Trim().Length > 0 || sections.Count > 0) Flush();
                title = line.Trim();
            }
            else body.AppendLine(line);
        }
        Flush();
        return sections.Where(s => s.Body.Length > 0 || s.Title != "Agreement").ToList();
    }
}

public static class AgreementConsistency
{
    // Run before the agreement is shown and again before it is signed. Any difference blocks the flow.
    public static List<string> Check(Quotation q, CreditAgreement a)
    {
        var problems = new List<string>();
        if (q.PriceHash.Length > 0 && QuotationPrice.Hash(q) != q.PriceHash)
            problems.Add("The price on the quotation no longer matches the price that was quoted.");
        if (q.DocumentHash.Length > 0 && DocumentGenerator.Hash(q.DocumentText) != q.DocumentHash)
            problems.Add("The quotation document has changed since it was issued.");
        if (DocumentGenerator.Hash(a.DocumentText) != a.DocumentHash)
            problems.Add("The agreement text has changed since it was created.");

        var inv = CultureInfo.InvariantCulture;
        var expected = new List<string>
        {
            string.Create(inv, $"Principal debt (amount you receive): R{q.Principal:0.00}"),
            string.Create(inv, $"Interest rate: {q.MonthlyRatePercent:0.##}% per month"),
            string.Create(inv, $"Initiation fee: R{q.InitiationFee:0.00}"),
            string.Create(inv, $"Service fee: R{q.ServiceFeePerMonth:0.00} a month"),
            string.Create(inv, $"Total cost of credit: R{q.TotalCostOfCredit:0.00}"),
            string.Create(inv, $"Total you repay: R{q.TotalRepayable:0.00}")
        };
        foreach (var line in EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? [])
            expected.Add(string.Create(inv, $"{line.Number}. {line.DueDate:yyyy-MM-dd}: R{line.Total:0.00}"));
        if (q.Insurance != InsuranceCover.None) expected.Add(string.Create(inv, $"R{q.InsurancePremiumPerMonth:0.00} a month"));

        foreach (var item in expected.Where(e => !a.DocumentText.Contains(e, StringComparison.Ordinal)))
            problems.Add($"The agreement does not show \"{item}\" as quoted.");
        return problems;
    }
}

public record OwnPolicy(string? Insurer, string? PolicyNumber, decimal? CoverAmount, decimal? MonthlyPremium, bool BenefitsConfirmed);

public static class InsuranceForms
{
    public const string Note = "Prepared by the system from your answers. The compliance officer must check the wording against the gazetted form before it is relied on.";

    public static string? Validate(OwnPolicy p, decimal principal)
    {
        if (string.IsNullOrWhiteSpace(p.Insurer)) return "Enter the name of your insurer.";
        if (string.IsNullOrWhiteSpace(p.PolicyNumber)) return "Enter your policy number.";
        if (p.CoverAmount is null or <= 0m) return "Enter the amount your policy pays out.";
        if (p.CoverAmount < principal) return string.Create(CultureInfo.InvariantCulture, $"Your policy must pay out at least the amount you borrow (R{principal:0.00}).");
        if (p.MonthlyPremium is null or < 0m) return "Enter what you pay for the policy each month.";
        if (!p.BenefitsConfirmed) return "Please confirm that your policy pays out what you owe on this loan if you die.";
        return null;
    }

    public static string Form21(Quotation q, InsuranceCover cover, decimal premium, decimal commission, decimal commissionPercent) =>
        string.Create(CultureInfo.InvariantCulture, $"""
            FORM 21: CREDIT LIFE INSURANCE DISCLOSURE
            Quotation: {q.QuotationNumber}
            You do not have to buy insurance from us. No cover is chosen for you.
            Your choices: (1) no cover, (2) our credit life policy, or (3) your own policy that gives at least the same benefits.
            Our policy ({(cover == InsuranceCover.LifeAndDisability ? "life cover with temporary disability cover" : "life cover")}): R{premium:0.00} a month.
            Commission the credit provider receives from this policy: R{commission:0.00} a month ({commissionPercent:0.##}% of the premium).
            What the insurer pays: the amount you still owe on this loan if you die{(cover == InsuranceCover.LifeAndDisability ? ", or your instalments while you cannot work" : "")}.
            """);

    public static string Form22(Quotation q, Customer c, OwnPolicy p) =>
        string.Create(CultureInfo.InvariantCulture, $"""
            FORM 22: CONSUMER'S NOTICE OF OWN CREDIT LIFE POLICY
            Quotation: {q.QuotationNumber}
            Consumer: {c.FirstName} {c.LastName}
            I choose to use my own credit life policy for this loan instead of the credit provider's policy.
            Insurer: {p.Insurer}
            Policy number: {p.PolicyNumber}
            Amount the policy pays out: R{p.CoverAmount:0.00}
            Monthly premium I pay: R{p.MonthlyPremium:0.00}
            {Note}
            """);

    public static string Form23(Quotation q, Customer c, OwnPolicy p) =>
        string.Create(CultureInfo.InvariantCulture, $"""
            FORM 23: CONFIRMATION OF THE BENEFITS OF THE CONSUMER'S OWN POLICY
            Quotation: {q.QuotationNumber}
            Consumer: {c.FirstName} {c.LastName}
            I confirm that policy {p.PolicyNumber} with {p.Insurer} pays out at least the amount I owe on this loan if I die.
            Confirmed by the consumer: {(p.BenefitsConfirmed ? "yes" : "no")}
            {Note}
            """);
}
