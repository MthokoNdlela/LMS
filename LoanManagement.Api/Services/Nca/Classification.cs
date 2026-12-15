using System.Text.RegularExpressions;

namespace LoanManagement.Api.Services.Nca;

public enum SizeCategory
{
    Small = 1,
    Intermediate = 2,
    Large = 3
}

public enum SubSector
{
    ShortTermCredit = 1,
    // Anything above the short term limits. Not offered until its pricing is set up and approved.
    UnsecuredCredit = 2
}

public record ClassificationRules(decimal SmallMax, decimal LargeMin, decimal ShortTermMaxPrincipal, int ShortTermMaxTermMonths);

public record Classification(SizeCategory Size, SubSector SubSector, bool IsOffered, string? Message);

// Requirement 1.3.
public static class AgreementClassifier
{
    public static Classification Classify(decimal principal, int termMonths, ClassificationRules rules)
    {
        var size = principal <= rules.SmallMax ? SizeCategory.Small
            : principal >= rules.LargeMin ? SizeCategory.Large
            : SizeCategory.Intermediate;

        var shortTerm = principal <= rules.ShortTermMaxPrincipal && termMonths <= rules.ShortTermMaxTermMonths;
        return shortTerm
            ? new(size, SubSector.ShortTermCredit, true, null)
            : new(size, SubSector.UnsecuredCredit, false,
                "This loan is above the short term credit limits. Pricing for it has not been set up, so it cannot be offered.");
    }
}

public record ChargeRequest(
    string Type,
    decimal Amount,
    decimal? Cap = null,
    bool DefaultEpisodeOpen = false,
    bool RequiredLetterRecorded = false,
    bool EnforcementEligible = false,
    decimal AccruedDuringDefault = 0m,
    decimal PrincipalAtDefault = 0m);

public record ChargeDecision(bool Allowed, string? Code, string? Message);

// Requirement 4.1: the only things that may be charged on a loan account, each with its cap and trigger.
// The ledger posting service must call this before posting anything other than a payment.
public static class ChargeCatalogue
{
    public static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>
    {
        ["Principal"] = "NCA section 101(1)(a)",
        ["InitiationFee"] = "NCA section 101(1)(b); Regulations 42(2) and 43",
        ["ServiceFee"] = "NCA section 101(1)(c); Regulation 44",
        ["Interest"] = "NCA section 101(1)(d); Regulation 42(1)",
        ["InsurancePremium"] = "NCA section 101(1)(e); Credit Life Insurance Regulations 2017",
        ["DefaultAdminCharge"] = "NCA section 101(1)(f); Regulation 46",
        ["CollectionCost"] = "NCA section 101(1)(g); Regulation 47"
    };

    private static readonly HashSet<string> AccruingInDefault =
        ["InitiationFee", "ServiceFee", "Interest", "InsurancePremium", "DefaultAdminCharge", "CollectionCost"];

    public static ChargeDecision Check(ChargeRequest r)
    {
        if (!Types.ContainsKey(r.Type))
            return Deny("UNKNOWN_CHARGE_TYPE", $"'{r.Type}' is not a permitted charge under section 101.");
        if (r.Amount <= 0m) return Deny("INVALID_AMOUNT", "A charge must be more than zero.");
        if (r.Cap is not null && r.Amount > r.Cap) return Deny("ABOVE_CAP", $"The amount of {r.Amount:0.00} is above the maximum of {r.Cap:0.00}.");

        if (r.Type == "DefaultAdminCharge" && !(r.DefaultEpisodeOpen && r.RequiredLetterRecorded))
            return Deny("TRIGGER_NOT_MET", "A default administration charge needs an open default and a recorded required letter.");
        if (r.Type == "CollectionCost" && !(r.DefaultEpisodeOpen && r.EnforcementEligible))
            return Deny("TRIGGER_NOT_MET", "Collection costs need an open default and a passed enforcement eligibility check.");

        // In duplum: charges that accrue during a default may not exceed the principal at the date of default.
        if (r.DefaultEpisodeOpen && AccruingInDefault.Contains(r.Type) && r.AccruedDuringDefault + r.Amount > r.PrincipalAtDefault)
            return Deny("IN_DUPLUM_LIMIT", "Charges during the default would exceed the unpaid principal at the date of default.");

        return new(true, null, null);
    }

    private static ChargeDecision Deny(string code, string message) => new(false, code, message);
}

public record ClauseHit(string RuleId, string Description, string Match);

// Requirement 5.3: wording that section 90(2) makes unlawful in a credit agreement. A hit is a warning for a
// legal reviewer, not a verdict, because the same words can be lawful in another sentence.
public static class ProhibitedClauses
{
    private record Rule(string Id, string Description, Regex Pattern);

    private static Rule R(string id, string description, string pattern) =>
        new(id, description, new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));

    private static readonly Rule[] Rules =
    [
        R("S90-WAIVER", "Waiver of consumer rights or the lender's duties", @"\bwaive[sd]?\b|\bwaiver\b|\brenounce"),
        R("S90-LIABILITY", "Exclusion of the lender's liability for its agents or warranties", @"not (be )?liable for (the )?(acts|actions|omissions)|exclude[sd]? (all )?(liability|warrant)"),
        R("S90-ACKNOWLEDGE", "Acknowledgement that no representations were made", @"no representations? (was|were|has been) made|acknowledges? (that )?no representation"),
        R("S90-FORFEIT", "Forfeiture of money", @"\bforfeit"),
        R("S90-AGENT", "Lender appointed as the consumer's agent", @"as (the )?(consumer'?s|borrower'?s) (agent|attorney)|appoint[s]? the (lender|credit provider) as"),
        R("S90-ENTRY", "Entry onto premises", @"enter (upon|onto|into) (the )?(consumer'?s )?premises|right of entry"),
        R("S90-POA", "Power of attorney given in advance", @"power of attorney|irrevocabl[ey] authori[sz]e"),
        R("S90-BLANK", "Signing of blank documents", @"blank (document|form|page)"),
        R("S90-COSTS", "Enforcement costs fixed in advance", @"(legal|collection|enforcement) costs? (of|at) (a )?(fixed|flat|\d+ ?%)"),
        R("S90-JURISDICTION", "Consent to the wrong court", @"consents? to the jurisdiction|jurisdiction of any court"),
        R("S90-ID-DOCUMENT", "Deposit of an identity document, bank card or PIN", @"\bPIN\b|identity (document|book)|bank card|\bID (book|document|card)\b"),
        R("S90-SETOFF", "Set-off against the consumer's deposits", @"set[- ]?off"),
        R("S90-VARIABLE", "Variable interest rate", @"variable (interest )?rate|rate (may|can|will) (be )?(vary|varied|change)")
    ];

    public static IReadOnlyList<ClauseHit> Scan(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var hits = new List<ClauseHit>();
        foreach (var rule in Rules)
        {
            var m = rule.Pattern.Match(text);
            if (m.Success) hits.Add(new ClauseHit(rule.Id, rule.Description, m.Value));
        }
        return hits;
    }
}
