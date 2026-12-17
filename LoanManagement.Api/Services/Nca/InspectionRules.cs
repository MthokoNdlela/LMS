using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

// ---- 9.7 Read-only auditor access with an end date ----

public static class AuditorAccess
{
    public const int DefaultMaxDays = 90;

    // Null when the account may be used now; otherwise the reason it may not.
    public static string? Check(DateTime? expiresAt, DateTime now) =>
        expiresAt is { } end && end <= now ? "The access period for this account has ended." : null;

    // An auditor must always have an end date, and it may not be further away than the limit. Other staff may have one too.
    public static string? ValidateGrant(UserRole role, DateTime? expiresAt, DateTime now, int maxDays)
    {
        if (role == UserRole.Applicant) return "Applicant accounts do not have an access period.";
        if (expiresAt is null) return role == UserRole.Auditor ? "An auditor account needs an end date for its access." : null;
        if (expiresAt <= now) return "The end date must be in the future.";
        if (role == UserRole.Auditor && expiresAt > now.AddDays(maxDays))
            return $"Auditor access cannot run longer than {maxDays} days. Extend it later if it is still needed.";
        return null;
    }

    // A token never outlives the account's access period.
    public static DateTime CapExpiry(DateTime tokenExpiry, DateTime? accessExpiresAt) =>
        accessExpiresAt is { } end && end < tokenExpiry ? end : tokenExpiry;
}

// ---- 9.2 Purpose for exports and bulk reports ----

public static class ExportPurposes
{
    public static readonly string[] All =
    [
        "Regulatory inspection", "Internal audit", "Management reporting", "Compliance monitoring",
        "Complaint or dispute investigation", "Consumer request", "Court or Tribunal order"
    ];

    // Returns the listed purpose in its standard spelling, or null when none or an unknown one was given.
    public static string? Normalise(string? purpose) =>
        All.FirstOrDefault(p => p.Equals(purpose?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class Csv
{
    private static readonly char[] Risky = ['=', '+', '-', '@', '\t', '\r'];

    // Text that starts like a formula is prefixed so a spreadsheet shows it instead of running it.
    public static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            bool b => b ? "true" : "false",
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime t => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            decimal m => m.ToString("0.00", CultureInfo.InvariantCulture),
            IFormattable f when value is not string => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        if (value is string && text.Length > 0 && Array.IndexOf(Risky, text[0]) >= 0) text = "'" + text;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    public static string Build(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', headers.Select(Cell))).Append('\n');
        foreach (var row in rows) sb.Append(string.Join(',', row.Select(Cell))).Append('\n');
        return sb.ToString();
    }
}

// ---- 8.1 Marketing sent against a consumer's choice ----

public record MarketingBreach(string Kind, int RecordId, int CustomerId, DateTime At, string Detail);

public static class MarketingBreaches
{
    private static readonly Regex Sharing = new(@"market|mailing list|\blist\b|lead|campaign|promot", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // The choice in force at a moment is the latest one made on or before it.
    public static MarketingPreference? InForce(IEnumerable<MarketingPreference> history, int customerId, DateTime at) =>
        history.Where(p => p.CustomerId == customerId && p.ChosenAt <= at).OrderByDescending(p => p.ChosenAt).ThenByDescending(p => p.Id).FirstOrDefault();

    // A message that was sent although the consumer's choice at that time excluded it, and a disclosure of the
    // consumer's details for marketing after the consumer opted out of list sharing.
    public static List<MarketingBreach> Find(
        IReadOnlyList<MarketingPreference> history,
        IEnumerable<(CommunicationSend Send, CommunicationKind Kind)> sends,
        IEnumerable<Disclosure> disclosures)
    {
        var found = new List<MarketingBreach>();

        foreach (var (send, kind) in sends.Where(s => !s.Send.Blocked))
        {
            var reason = MarketingService.BlockReason(InForce(history, send.CustomerId, send.SentAt), kind, send.Channel);
            if (reason is not null) found.Add(new("Message", send.Id, send.CustomerId, send.SentAt, $"{send.Channel} message sent. {reason}"));
        }

        foreach (var d in disclosures.Where(d => Sharing.IsMatch(d.Purpose)))
            if (InForce(history, d.CustomerId, d.At)?.OptOutListSharing == true)
                found.Add(new("Disclosure", d.Id, d.CustomerId, d.At, $"Details given to {d.Recipient} for \"{d.Purpose}\" after the consumer opted out of list sharing."));

        return found.OrderByDescending(b => b.At).ToList();
    }
}

// ---- 9.7 Certificate display at each premises ----

public static class CertificateDisplay
{
    // The reminder is due until someone confirms the certificate is on display, and again after the check period
    // or when a new certificate has replaced the one that was confirmed.
    public static bool ReminderDue(Premises premises, int? currentCertificateId, DateOnly today, int checkDays) =>
        premises.IsActive
        && (premises.DisplayConfirmedOn is null
            || premises.DisplayConfirmedOn.Value.AddDays(Math.Max(checkDays, 1)) <= today
            || (currentCertificateId is not null && premises.CertificateId != currentCertificateId));
}
