using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public record NameMatchResult(bool Matches, string? Reason);

// Requirement 10.8: the account holder's name on the bank account must match the name on the consumer's verified
// identity. The comparison forgives what a person may fairly differ on (capital letters, spaces, hyphens, accents,
// initials, the order of names, titles and extra given names) and nothing else.
public static partial class AccountHolderName
{
    private static readonly HashSet<string> Titles =
        ["mr", "mrs", "ms", "miss", "mx", "dr", "prof", "me", "mev", "mnr", "adv", "rev", "sir", "snr", "jnr"];

    [GeneratedRegex(@"[&/+]|\b(and|en)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Joint();

    public static IReadOnlyList<string> Tokens(string? name)
    {
        var decomposed = (name ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetter(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    public static NameMatchResult Matches(string? holderName, string? firstNames, string? lastName)
    {
        if (string.IsNullOrWhiteSpace(holderName)) return new(false, "Enter the name of the account holder.");
        if (Joint().IsMatch(holderName))
            return new(false, "The account must be in your name only. A joint or shared account cannot be used for the payout.");

        var surname = Tokens(lastName);
        var given = Tokens(firstNames);
        if (surname.Count == 0 || given.Count == 0)
            return new(false, "We do not have your full name on record, so we cannot match the account holder.");

        var holder = Tokens(holderName).Where(t => !Titles.Contains(t)).ToList();
        var remaining = RemoveSurname(holder, surname);
        if (remaining is null) return new(false, "The surname on the account does not match your name on our records.");
        if (remaining.Count == 0) return new(false, "The account holder name needs your first name or initial as well as your surname.");
        return remaining.Any(t => GivenNameMatches(t, given))
            ? new(true, null)
            : new(false, "The first name or initial on the account does not match your name on our records.");
    }

    // The surname must be on the account, in full or in part: a double-barrelled name may be held under one part. Small
    // particles ("van", "de") do not count on their own.
    private static readonly HashSet<string> Particles = ["van", "der", "den", "de", "du", "la", "le", "von", "ten", "ter", "da", "di"];

    private static List<string>? RemoveSurname(List<string> holder, IReadOnlyList<string> surname)
    {
        var core = surname.Where(t => !Particles.Contains(t)).ToList();
        if (core.Count == 0) core = surname.ToList();

        var rest = holder.ToList();
        var matched = 0;
        foreach (var part in surname)
        {
            var at = rest.IndexOf(part);
            if (at < 0) continue;
            rest.RemoveAt(at);
            if (core.Contains(part)) matched++;
        }
        if (matched > 0) return rest;

        // Run together ("SmithJones").
        var compact = string.Concat(surname);
        for (var length = 1; length <= Math.Min(4, holder.Count); length++)
        for (var start = 0; start + length <= holder.Count; start++)
        {
            if (string.Concat(holder.Skip(start).Take(length)) != compact) continue;
            var left = holder.ToList();
            left.RemoveRange(start, length);
            return left;
        }
        return null;
    }

    private static bool GivenNameMatches(string token, IReadOnlyList<string> given)
    {
        if (given.Contains(token)) return true;
        if (token.Length > 4) return false;
        // An initial, or the initials of several given names ("S", "ST").
        var initials = string.Concat(given.Select(g => g[0]));
        return token.Length == 1 ? initials.Contains(token[0]) : initials.StartsWith(token, StringComparison.Ordinal);
    }
}

public record BankDetailCheck(IReadOnlyList<string> Errors, string Digits, string BranchDigits);

// The format of bank details, the masked form kept for display and the token used to recognise the same account again.
public static class BankDetailRules
{
    public static BankDetailCheck Validate(string? bankName, string? branchCode, string? accountNumber, string? holderName)
    {
        var errors = new List<string>();
        var digits = new string((accountNumber ?? "").Where(char.IsAsciiDigit).ToArray());
        var branch = new string((branchCode ?? "").Where(char.IsAsciiDigit).ToArray());

        if (string.IsNullOrWhiteSpace(bankName) || bankName.Trim().Length > 100) errors.Add("Enter the name of your bank.");
        if (branch.Length != 6) errors.Add("The branch code has six digits.");
        if (digits.Length is < 6 or > 16) errors.Add("Enter your full account number, using digits only.");
        if (string.IsNullOrWhiteSpace(holderName) || holderName.Trim().Length > 200) errors.Add("Enter the name of the account holder exactly as the bank shows it.");
        return new(errors, digits, branch);
    }

    public static string Mask(string digits) => "****" + digits[^4..];

    // The same formula as a debit order authority, so one account is recognised wherever it is used.
    public static string Token(string bankName, string digits) => Hashing.Sha($"{bankName.Trim().ToUpperInvariant()}|{digits}");
}

// Requirement 10.8: no set-off against other deposits and no priority over other creditors, in any wording the consumer sees.
public static partial class PaymentWordingRules
{
    [GeneratedRegex(@"set[- ]?off|\bpriority\b|(ahead of|before|preference (over|above)|rank(s|ing)? above) (any |all )?(the )?(consumer'?s |your )?other creditors|first claim", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();

    public static IReadOnlyList<string> Scan(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return Forbidden().Matches(text).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

public record DebitOrderWordingInput(
    string Company, string Holder, string Bank, string AccountType, string AccountMasked, string LoanNumber, decimal MaxAmount, IReadOnlyList<DateOnly> Dates);

// The words the consumer sees and agrees to for a debit order authority (section 124). They name the account, the
// obligation, the amount and the dates. The version changes whenever the words change.
public static class DebitOrderWording
{
    public const string Version = "debit-order-v1";

    public static string Build(DebitOrderWordingInput w)
    {
        var dates = w.Dates.Count == 0 ? "on each due date" : string.Join(", ", w.Dates.Select(d => d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)));
        return
            $"I, {w.Holder}, allow {w.Company} to collect money from my {w.Bank} {w.AccountType} account {w.AccountMasked}.\n" +
            $"What for: the monthly instalments of my loan {w.LoanNumber}, and nothing else.\n" +
            $"How much: only the amount that is due on the day, never more than R{Money.Rand(w.MaxAmount)}.\n" +
            $"When: on or after each due date until that instalment is paid. The due dates are {dates}.\n" +
            "Before the first collection we will send you a notice (Form 27) that shows this account and these terms.\n" +
            "You can cancel this at any time by telling us. We cannot take money from any other account, and this does not change what I owe or when.";
    }
}

public record PayoutCondition(string Key, bool Met, string Message);

public enum PayoutMode
{
    Refuse = 0,
    Simulate = 1,
    Live = 2
}

public record PayoutModeDecision(PayoutMode Mode, string? Reason);

public static class PayoutRules
{
    // A mock provider can only ever simulate, and only in test mode. A real provider is used only in production, and
    // never for a loan that was made in test mode.
    public static PayoutModeDecision Decide(LendingMode mode, bool gatewayIsMock, bool loanIsTest) => mode switch
    {
        LendingMode.Blocked => new(PayoutMode.Refuse, "New lending and payouts are blocked at the moment."),
        LendingMode.Sandbox when gatewayIsMock => new(PayoutMode.Simulate, null),
        LendingMode.Sandbox => new(PayoutMode.Refuse, "A live payout provider cannot be used while the system is in test mode."),
        _ when loanIsTest => new(PayoutMode.Refuse, "This loan was made in test mode, so no real money can be paid out for it."),
        _ when gatewayIsMock => new(PayoutMode.Refuse, "No payout provider is connected, so no money can be paid out."),
        _ => new(PayoutMode.Live, null)
    };

    // The signing evidence that must be on file before any money leaves the company.
    public static IReadOnlyList<string> EvidencePackMissing(CreditAgreement agreement, bool copyDelivered)
    {
        var missing = new List<string>();
        if (agreement.Status != AgreementStatus.Signed) missing.Add("The agreement is not signed.");
        if (agreement.SignedAt is null || string.IsNullOrWhiteSpace(agreement.SignedBy)) missing.Add("The time and name of the signer are not recorded.");
        if (agreement.SignatureMethod is null || string.IsNullOrWhiteSpace(agreement.SignatureReference)) missing.Add("The signature reference is missing.");
        if (string.IsNullOrWhiteSpace(agreement.EvidenceJson) || agreement.EvidenceJson == "{}") missing.Add("The signing evidence record is missing.");
        if (string.IsNullOrWhiteSpace(agreement.DocumentHash)) missing.Add("The agreement fingerprint is missing.");
        if (agreement.SigningPlace is null) missing.Add("The place of signing is not recorded.");
        if (!copyDelivered) missing.Add("The signed copy has not been delivered to the consumer.");
        return missing;
    }

    // Each failed attempt waits a little longer than the one before.
    public static DateTime NextAttempt(DateTime now, int attemptsMade, int delayMinutes) =>
        now.AddMinutes(Math.Max(1, delayMinutes) * Math.Max(1, attemptsMade));
}
