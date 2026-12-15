using System.Text.Json;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public record ModelVariable(string Name, decimal Weight);

public record VariableCheck(
    IReadOnlyList<string> Prohibited, IReadOnlyList<string> Proxies, IReadOnlyList<string> Unknown, IReadOnlyList<string> Duplicates)
{
    public bool IsAcceptable => Prohibited.Count == 0 && Unknown.Count == 0 && Duplicates.Count == 0;
}

// Requirement 3.5: grounds in section 9(3) of the Constitution may never be a scoring input, and known proxies
// are flagged for a human to review. Age is a legal capacity check only, never a scoring factor.
public static class ProhibitedVariables
{
    public static readonly IReadOnlyDictionary<string, string> Grounds = new Dictionary<string, string>
    {
        ["race"] = "Race", ["gender"] = "Gender", ["sex"] = "Sex", ["pregnan"] = "Pregnancy", ["marital"] = "Marital status",
        ["ethnic"] = "Ethnic or social origin", ["socialorigin"] = "Ethnic or social origin", ["colour"] = "Colour", ["color"] = "Colour",
        ["sexualorientation"] = "Sexual orientation", ["age"] = "Age", ["dateofbirth"] = "Age (date of birth)", ["birth"] = "Birth",
        ["disab"] = "Disability", ["religion"] = "Religion", ["conscience"] = "Conscience", ["belief"] = "Belief",
        ["culture"] = "Culture", ["language"] = "Language"
    };

    // Variables that can stand in for a prohibited ground. They are allowed only after review.
    public static readonly IReadOnlyDictionary<string, string> Proxies = new Dictionary<string, string>
    {
        ["postalcode"] = "Postal code can reflect race through historical settlement patterns",
        ["suburb"] = "Suburb can reflect race through historical settlement patterns",
        ["city"] = "Place of residence can act as a proxy",
        ["province"] = "Place of residence can act as a proxy",
        ["firstname"] = "Names can reveal gender, culture or ethnic origin",
        ["lastname"] = "Names can reveal culture or ethnic origin",
        ["surname"] = "Names can reveal culture or ethnic origin",
        ["employer"] = "Employer can act as a proxy for several grounds",
        ["title"] = "A title can reveal sex or marital status",
        ["nationality"] = "Nationality can act as a proxy for ethnic origin"
    };

    private static string Normalise(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public static VariableCheck Check(IEnumerable<string> names)
    {
        var list = names.ToList();
        var prohibited = new List<string>();
        var proxies = new List<string>();
        var unknown = new List<string>();

        foreach (var name in list)
        {
            var n = Normalise(name);
            var ground = Grounds.FirstOrDefault(g => n.Contains(g.Key));
            if (ground.Key is not null) prohibited.Add($"{name}: {ground.Value} is a prohibited ground");
            else if (Proxies.FirstOrDefault(p => n.Contains(p.Key)) is { Key: not null } proxy) proxies.Add($"{name}: {proxy.Value}");
            else if (!ScoreFeatures.Catalogue.ContainsKey(name)) unknown.Add($"{name}: not a known scoring feature");
        }

        // A prohibited name is reported as such even if it is also unknown.
        unknown.RemoveAll(u => prohibited.Any(p => p.StartsWith(u.Split(':')[0] + ":")));
        var duplicates = list.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        return new VariableCheck(prohibited, proxies, unknown, duplicates);
    }
}

public static class ScoreFeatures
{
    public const string BureauScore = "BureauScore";
    public const string DiscretionaryRatio = "DiscretionaryRatio";
    public const string LatePayments = "LatePayments";
    public const string MaxDaysInArrears = "MaxDaysInArrears";
    public const string ExistingObligationsRatio = "ExistingObligationsRatio";

    public static readonly IReadOnlyDictionary<string, string> Catalogue = new Dictionary<string, string>
    {
        [BureauScore] = "Credit bureau score",
        [DiscretionaryRatio] = "Discretionary income left after the loan, as a percentage of gross income",
        [LatePayments] = "Number of late payments on earlier loans with us",
        [MaxDaysInArrears] = "Longest arrears on earlier loans with us, in days",
        [ExistingObligationsRatio] = "Existing monthly credit obligations as a percentage of gross income"
    };
}

public record ScoreInputs(
    int? BureauScore, decimal GrossIncome, decimal DiscretionaryAfterLoan, int LatePayments, int MaxDaysInArrears,
    decimal ExistingObligations);

public record ScoreResult(decimal Score, bool Approved, IReadOnlyDictionary<string, decimal> Contributions);

// A deterministic additive scorecard: base score plus weight times value for each variable.
public static class ScoringEngine
{
    public static List<ModelVariable> ParseVariables(string json) =>
        JsonSerializer.Deserialize<List<ModelVariable>>(json, EvidenceJson.Options) ?? [];

    public static decimal FeatureValue(string name, ScoreInputs i) => name switch
    {
        ScoreFeatures.BureauScore => i.BureauScore ?? 0,
        ScoreFeatures.DiscretionaryRatio => i.GrossIncome > 0m ? Math.Round(i.DiscretionaryAfterLoan / i.GrossIncome * 100m, 2) : 0m,
        ScoreFeatures.LatePayments => i.LatePayments,
        ScoreFeatures.MaxDaysInArrears => i.MaxDaysInArrears,
        ScoreFeatures.ExistingObligationsRatio => i.GrossIncome > 0m ? Math.Round(i.ExistingObligations / i.GrossIncome * 100m, 2) : 0m,
        _ => throw new InvalidOperationException($"'{name}' is not a scoring feature.")
    };

    public static ScoreResult Score(IReadOnlyList<ModelVariable> variables, decimal baseScore, decimal cutOff, ScoreInputs inputs)
    {
        var contributions = variables.ToDictionary(v => v.Name, v => Math.Round(v.Weight * FeatureValue(v.Name, inputs), 2));
        var score = Math.Clamp(Math.Round(baseScore + contributions.Values.Sum(), 2), 0m, 1000m);
        return new ScoreResult(score, score >= cutOff, contributions);
    }
}

public record GroupStat(
    string Dimension, string Group, int Applications, int Approved, int Declined, int Referred, decimal ApprovalRatePercent,
    decimal AverageMonthlyRate, string? TopDeclineReason, bool MaterialDisparity);

// The monitoring report compares outcomes across groups using only information we lawfully hold. A group is flagged when
// its approval rate is below four fifths of the best group's rate (the usual disparate impact guide).
public static class OutcomeMonitoring
{
    public const int MinimumGroupSize = 5;
    public const decimal DisparityRatio = 0.8m;

    public record Row(string Dimension, string Group, DecisionOutcome Outcome, decimal MonthlyRate, string? ReasonCode);

    public static List<GroupStat> Compare(IEnumerable<Row> rows)
    {
        var result = new List<GroupStat>();
        foreach (var dimension in rows.GroupBy(r => r.Dimension))
        {
            var stats = dimension.GroupBy(r => r.Group).Select(g =>
            {
                var n = g.Count();
                var approved = g.Count(r => r.Outcome == DecisionOutcome.Approved);
                var rate = n == 0 ? 0m : Math.Round(approved * 100m / n, 2);
                var top = g.Where(r => r.Outcome != DecisionOutcome.Approved && r.ReasonCode is not null)
                    .GroupBy(r => r.ReasonCode!).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault();
                return new GroupStat(dimension.Key, g.Key, n, approved, g.Count(r => r.Outcome == DecisionOutcome.Declined),
                    g.Count(r => r.Outcome == DecisionOutcome.Referred), rate,
                    n == 0 ? 0m : Math.Round(g.Where(r => r.MonthlyRate > 0m).Select(r => r.MonthlyRate).DefaultIfEmpty(0m).Average(), 2),
                    top, false);
            }).ToList();

            var best = stats.Where(s => s.Applications >= MinimumGroupSize).Select(s => s.ApprovalRatePercent).DefaultIfEmpty(0m).Max();
            result.AddRange(stats.Select(s => s with
            {
                MaterialDisparity = best > 0m && s.Applications >= MinimumGroupSize && s.ApprovalRatePercent < best * DisparityRatio
            }));
        }
        return result.OrderBy(s => s.Dimension).ThenBy(s => s.Group).ToList();
    }

    public static string AgeBand(int age) => age switch { < 25 => "18-24", < 35 => "25-34", < 45 => "35-44", < 55 => "45-54", _ => "55+" };
}
