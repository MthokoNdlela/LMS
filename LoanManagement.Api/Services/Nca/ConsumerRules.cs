using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

// ---- 10.2 Passwords ----

public static class PasswordPolicy
{
    public const int MinLength = 10;
    public const int MaxLength = 128;

    private static readonly string[] Common =
    [
        "password", "passw0rd", "12345678", "123456789", "1234567890", "qwerty", "qwertyuiop", "letmein", "welcome", "iloveyou",
        "admin", "abc123", "monkey", "dragon", "football", "sunshine"
    ];

    // Returns what is wrong, in plain words. An empty list means the password is acceptable.
    public static List<string> Check(string? password, params string?[] personal)
    {
        var problems = new List<string>();
        var p = password ?? "";
        if (p.Length < MinLength) problems.Add($"Use at least {MinLength} characters.");
        if (p.Length > MaxLength) problems.Add($"Use no more than {MaxLength} characters.");
        if (!p.Any(char.IsUpper)) problems.Add("Add a capital letter.");
        if (!p.Any(char.IsLower)) problems.Add("Add a small letter.");
        if (!p.Any(char.IsDigit)) problems.Add("Add a number.");
        if (p.Length > 0 && p.Distinct().Count() < 5) problems.Add("Use a mix of different characters, not the same few repeated.");

        var lower = p.ToLowerInvariant();
        if (Common.Any(c => lower.Contains(c))) problems.Add("Do not use a common password such as \"password\" or \"12345678\".");
        foreach (var item in personal.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var part = item!.Split('@')[0].Trim().ToLowerInvariant();
            if (part.Length >= 4 && lower.Contains(part)) { problems.Add("Do not use your name, email address or username in your password."); break; }
        }
        return problems;
    }
}

// ---- 10.2 Sign-in lockout ----

public static class SignInLockout
{
    public const int MaxFailures = 5;
    public const int LockMinutes = 15;

    public static bool IsLocked(DateTime? lockedUntil, DateTime now) => lockedUntil is { } end && end > now;

    public static int MinutesLeft(DateTime? lockedUntil, DateTime now) =>
        lockedUntil is { } end && end > now ? Math.Max(1, (int)Math.Ceiling((end - now).TotalMinutes)) : 0;

    // After the allowed number of wrong passwords the account is locked for a while, and the count starts again.
    public static (int Failures, DateTime? LockedUntil) OnFailure(int failures, DateTime now) =>
        failures + 1 >= MaxFailures ? (0, now.AddMinutes(LockMinutes)) : (failures + 1, null);
}

// ---- 10.2 One-time PINs ----

public static class OtpRules
{
    public const int Digits = 6;
    public const int ValidMinutes = 10;
    public const int MaxAttempts = 5;
    public const int ResendSeconds = 60;
    public const int MaxPerHour = 6;
    public const int StepUpTokenMinutes = 10;

    public static string NewCode() => RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, Digits)).ToString($"D{Digits}");

    public static string NewSalt() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static string Hash(string code, string salt) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{code}")));

    public static bool Matches(string code, string salt, string hash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(code.Trim(), salt)), Encoding.UTF8.GetBytes(hash));

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

// ---- 10.2 Contact details ----

public static class ContactRules
{
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);

    // A South African mobile number in international form (+27 and nine digits starting with 6, 7 or 8), or null.
    public static string? NormaliseMobile(string? value)
    {
        var digits = new string((value ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("0027")) digits = digits[4..];
        else if (digits.StartsWith("27") && digits.Length == 11) digits = digits[2..];
        else if (digits.StartsWith('0') && digits.Length == 10) digits = digits[1..];
        return digits.Length == 9 && digits[0] is '6' or '7' or '8' ? $"+27{digits}" : null;
    }

    public static string? NormaliseEmail(string? value)
    {
        var email = (value ?? "").Trim().ToLowerInvariant();
        return email.Length is > 5 and <= 200 && EmailPattern.IsMatch(email) ? email : null;
    }

    public static string MaskMobile(string? mobile) => mobile is { Length: > 4 } ? new string('*', mobile.Length - 4) + mobile[^4..] : "****";

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrEmpty(email) || !email.Contains('@')) return "****";
        var at = email.IndexOf('@');
        return email[0] + new string('*', Math.Max(1, at - 1)) + email[at..];
    }
}

// ---- 10.2 The wording the consumer sees beside each choice. It is stored with the choice. ----

public static class PreferenceWording
{
    public const string Version = "v1";

    public static string Text(PreferenceKind kind) => kind switch
    {
        PreferenceKind.Language => "I want my documents in this official language.",
        PreferenceKind.DocumentDelivery =>
            "Send the documents the law says I must receive by this method. I understand that some notices must be sent in the way the law sets, even if I choose something else here.",
        PreferenceKind.NoticeAddress =>
            "This is the physical address where I want to receive legal notices. I will tell you in writing if it changes.",
        PreferenceKind.NoticeEmail => "You may send me notices at this email address.",
        PreferenceKind.Section129Delivery =>
            "If I fall behind with my payments, send my default notice by registered mail to my address for notices, or deliver it personally to an adult at the place I name.",
        _ => ""
    };

    // Changing these needs a fresh one-time PIN, because they decide where legal documents go.
    public static bool NeedsStepUp(PreferenceKind kind) => kind != PreferenceKind.Language;

    public static readonly DeliveryChannel[] DocumentChannels = [DeliveryChannel.Email, DeliveryChannel.Sms, DeliveryChannel.Post, DeliveryChannel.InPerson];
}
