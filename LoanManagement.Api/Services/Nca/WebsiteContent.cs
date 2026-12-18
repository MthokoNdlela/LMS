using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public record ContentIssue(string Code, string Message);

public record ContentCheckResult(IReadOnlyList<ContentIssue> Issues, decimal ReadingGrade)
{
    public bool Passes => Issues.Count == 0;
}

// ---- 10.1 What may be published on the public site ----
//
// A public page is an advertisement for credit. It may not promise approval without checks, and it may not state a
// rate, fee or amount in typed text, because the figures must come from the live product through merge fields.
public static class WebsiteContent
{
    public const decimal DefaultMaxReadingGrade = 10m;

    public static readonly string[] MergeFields =
    [
        "FirstLoanRate", "SubsequentLoanRate", "ServiceFee", "MinAmount", "MaxAmount", "MaxTerm",
        "CompanyName", "RegistrationNumber", "RegisteredAddress", "ContactEmail", "ContactPhone"
    ];

    // Claims that cannot be true when every loan needs a full affordability assessment.
    public static readonly string[] BannedPhrases =
    [
        "guaranteed approval", "guaranteed loan", "guaranteed cash", "guaranteed to be approved", "no credit check", "no credit checks",
        "no checks", "without a credit check", "without any checks", "instant cash", "instant approval", "instant loan", "pre-approved",
        "pre approved", "approved in minutes", "everyone is approved", "everyone qualifies", "blacklisted welcome", "cash in minutes"
    ];

    private static readonly Regex Field = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex Figure = new(@"\bR\s?\d|\d+(\.\d+)?\s?%", RegexOptions.Compiled);

    private static string Normalise(string text) =>
        Regex.Replace(text.ToLowerInvariant().Replace('-', ' ').Replace('\u2011', ' '), @"\s+", " ");

    public static ContentCheckResult Check(string title, string body, SitePageKind kind, decimal maxReadingGrade)
    {
        var issues = new List<ContentIssue>();
        var all = $"{title}\n{body}";

        if (string.IsNullOrWhiteSpace(title)) issues.Add(new("TITLE_MISSING", "Give the page a title."));
        if (string.IsNullOrWhiteSpace(body)) issues.Add(new("BODY_MISSING", "The page has no text."));

        var normalised = Normalise(all);
        foreach (var phrase in BannedPhrases.Where(p => normalised.Contains(p)))
            issues.Add(new("BANNED_PHRASE", $"\"{phrase}\" cannot be used. Every loan needs a full affordability check, so the site must not promise approval or cash without checks."));

        foreach (var name in Field.Matches(all).Select(m => m.Groups[1].Value).Distinct().Where(n => !MergeFields.Contains(n)))
            issues.Add(new("UNKNOWN_FIELD", $"{{{{{name}}}}} is not a known merge field. Use one of: {string.Join(", ", MergeFields)}."));

        if (Figure.IsMatch(Field.Replace(all, "")))
            issues.Add(new("TYPED_FIGURE", "Rates, fees and amounts must use merge fields such as {{FirstLoanRate}} or {{MaxAmount}}, not typed figures, so the site always shows the current figures."));

        var grade = ReadingGrade(body);
        if (kind == SitePageKind.Marketing && grade > maxReadingGrade)
            issues.Add(new("READING_LEVEL", $"The text reads at grade {grade:0.#}. Aim for grade {maxReadingGrade:0.#} or lower: shorter sentences and simpler words."));

        return new ContentCheckResult(issues, grade);
    }

    // Flesch-Kincaid grade level. Merge fields count as one short word, and headings and bullets count as sentences.
    public static decimal ReadingGrade(string body)
    {
        var text = Field.Replace(body ?? "", "5");
        var sentences = Regex.Split(text, @"(?<=[.!?])\s+|\n+").Where(s => Regex.IsMatch(s, @"[A-Za-z0-9]")).ToList();
        var words = Regex.Matches(text, @"[A-Za-z0-9']+").Select(m => m.Value).ToList();
        if (sentences.Count == 0 || words.Count == 0) return 0m;

        var syllables = words.Sum(Syllables);
        var grade = 0.39 * words.Count / sentences.Count + 11.8 * syllables / words.Count - 15.59;
        return Math.Round((decimal)Math.Max(0, grade), 1);
    }

    private static int Syllables(string word)
    {
        var w = word.ToLowerInvariant();
        if (w.Length <= 3 || w.All(char.IsDigit)) return 1;
        w = Regex.Replace(w, @"(?:[^laeiouy]es|ed|[^laeiouy]e)$", "");
        w = Regex.Replace(w, @"^y", "");
        return Math.Max(1, Regex.Matches(w, @"[aeiouy]{1,2}").Count);
    }

    // Fills the merge fields. Unknown fields are left as they are, which the check rejects before publication.
    public static string Render(string body, IReadOnlyDictionary<string, string> values) =>
        Field.Replace(body, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
}
