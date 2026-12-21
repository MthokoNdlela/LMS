namespace LoanManagement.Api.Services.Nca;

public record FraudInput(
    string Trigger,
    IReadOnlyList<int> SameIdentityNumber, IReadOnlyList<int> SamePhone, IReadOnlyList<int> SameEmail, IReadOnlyList<int> SameBankAccount,
    IReadOnlyList<int> SameDevice, int ApplicationsFromDevice24h, double? HoursSinceEarlierApplication, bool OpenDocumentFlag,
    double? HoursSinceBankChange);

public record FraudThresholds(int DeviceApplications24h, int RapidReapplicationHours, int RecentBankChangeHours);

public record FraudHit(string Code, string Signal, string Detail, int? OtherCustomerId);

// ---- 10.13 Fraud rules: velocity and overlap ----
//
// These rules look only at the signals in Signals: whether contact details, an identity number, a bank account or a device are
// shared with another customer, and how often applications arrive. They never look at a name, an address, a place, an age, a
// language or anything about the person. A hit never declines an application; it sends it to a credit officer, and the
// applicant can explain a mistake. The list is checked against the prohibited grounds and known proxies (requirement 3.5).
public static class FraudRules
{
    public const string RuleVersion = "FRAUD-1.0";
    public const string Submit = "Submit";
    public const string BankChange = "BankChange";
    public const string ContactChange = "ContactChange";

    public const string SharedIdentityNumber = "SharedIdentityNumber";
    public const string SharedPhoneNumber = "SharedPhoneNumber";
    public const string SharedEmailAddress = "SharedEmailAddress";
    public const string SharedBankAccount = "SharedBankAccount";
    public const string SharedDevice = "SharedDevice";
    public const string ApplicationsPerDevice = "ApplicationsPerDevice";
    public const string RapidReapplication = "RapidReapplication";
    public const string DocumentFlagged = "DocumentFlagged";
    public const string RecentBankChange = "RecentBankChange";

    public static readonly IReadOnlyDictionary<string, string> Signals = new Dictionary<string, string>
    {
        [SharedIdentityNumber] = "The identity number is also on another customer record",
        [SharedPhoneNumber] = "The cell phone number is also on another customer record",
        [SharedEmailAddress] = "The email address is also on another customer record",
        [SharedBankAccount] = "The bank account is also on another customer record",
        [SharedDevice] = "The device (address and browser) was also used by another customer",
        [ApplicationsPerDevice] = "Many applications came from one device in 24 hours",
        [RapidReapplication] = "An application followed the same person's earlier application within hours",
        [DocumentFlagged] = "A document the person uploaded is waiting for a credit officer's check",
        [RecentBankChange] = "The bank account was changed shortly before the application"
    };

    private static readonly Dictionary<string, string> Codes = new()
    {
        [SharedIdentityNumber] = "FR01_SHARED_ID", [SharedPhoneNumber] = "FR02_SHARED_PHONE", [SharedEmailAddress] = "FR03_SHARED_EMAIL",
        [SharedBankAccount] = "FR04_SHARED_BANK", [SharedDevice] = "FR05_SHARED_DEVICE", [ApplicationsPerDevice] = "FR06_DEVICE_VOLUME",
        [RapidReapplication] = "FR07_RAPID_REAPPLY", [DocumentFlagged] = "FR08_DOCUMENT_FLAG", [RecentBankChange] = "FR09_BANK_CHANGE"
    };

    public static string CodeFor(string signal) => Codes[signal];

    // The words the consumer is shown. They do not say which rule matched or whose record it is.
    public const string ConsumerMessage =
        "We need to check a few details before we can finish your application. This does not mean your application has been refused. " +
        "If something is wrong, or you can explain it, tell us below and a credit officer will read it.";

    public static string DeviceHash(string? ipAddress, string? userAgent)
    {
        var text = $"{ipAddress?.Trim()}|{userAgent?.Trim()}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..32];
    }

    public static IReadOnlyList<FraudHit> Evaluate(FraudInput i, FraudThresholds t)
    {
        var hits = new List<FraudHit>();
        void Each(IReadOnlyList<int> others, string signal, string detail)
        {
            foreach (var other in others.Distinct()) hits.Add(new(CodeFor(signal), signal, detail, other));
        }

        Each(i.SameIdentityNumber, SharedIdentityNumber, "Another customer record has the same identity number.");
        Each(i.SamePhone, SharedPhoneNumber, "Another customer record has the same cell phone number.");
        Each(i.SameEmail, SharedEmailAddress, "Another customer record has the same email address.");
        Each(i.SameBankAccount, SharedBankAccount, "Another customer record uses the same bank account.");
        if (i.Trigger == Submit) Each(i.SameDevice, SharedDevice, "Another customer applied from the same device.");

        if (i.Trigger == Submit)
        {
            if (t.DeviceApplications24h > 0 && i.ApplicationsFromDevice24h >= t.DeviceApplications24h)
                hits.Add(new(CodeFor(ApplicationsPerDevice), ApplicationsPerDevice, $"{i.ApplicationsFromDevice24h} applications came from this device in 24 hours.", null));
            if (i.HoursSinceEarlierApplication is { } gap && t.RapidReapplicationHours > 0 && gap < t.RapidReapplicationHours)
                hits.Add(new(CodeFor(RapidReapplication), RapidReapplication, $"This application came {gap:0.#} hours after the same person's earlier application.", null));
            if (i.OpenDocumentFlag)
                hits.Add(new(CodeFor(DocumentFlagged), DocumentFlagged, "A document on this application is waiting for a credit officer's check.", null));
            if (i.HoursSinceBankChange is { } since && t.RecentBankChangeHours > 0 && since < t.RecentBankChangeHours)
                hits.Add(new(CodeFor(RecentBankChange), RecentBankChange, $"The bank account was changed {since:0.#} hours before the application.", null));
        }
        return hits;
    }
}
