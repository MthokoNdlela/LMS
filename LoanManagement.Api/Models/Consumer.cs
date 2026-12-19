namespace LoanManagement.Api.Models;

// ---- 10.2 Consumer accounts: one-time PINs, versioned preferences and duplicate detection ----

public enum OtpPurpose
{
    VerifyMobile = 1,
    VerifyEmail = 2,
    StepUp = 3,
    Recovery = 4
}

// A one-time PIN. Only a salted hash of the code is kept. A step-up PIN that has been entered correctly yields a
// single-use token, so the sensitive change that follows is tied to a fresh check by the same person.
public class OneTimePin
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public OtpPurpose Purpose { get; set; }
    public DeliveryChannel Channel { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string Salt { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? TokenHash { get; set; }
    public DateTime? TokenExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
}

public enum PreferenceKind
{
    Language = 1,
    DocumentDelivery = 2,
    NoticeAddress = 3,
    NoticeEmail = 4,
    Section129Delivery = 5
}

// Each choice the consumer makes is a new row with the wording they were shown and the time. Rows are never edited.
public class PreferenceRecord
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public PreferenceKind Kind { get; set; }
    public string Value { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string WordingVersion { get; set; } = string.Empty;
    public string WordingText { get; set; } = string.Empty;
    public string Channel { get; set; } = "Website";
    public string RecordedBy { get; set; } = string.Empty;
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
}

public enum DuplicateReason
{
    NationalId = 1,
    Phone = 2,
    Email = 3,
    BankAccount = 4
}

public enum DuplicateStatus
{
    Open = 1,
    Dismissed = 2,
    Confirmed = 3
}

// Two customer records that may be the same person. A person at the desk looks at it before anything is merged.
public class DuplicateCandidate
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int OtherCustomerId { get; set; }
    public DuplicateReason Reason { get; set; }
    public string Detail { get; set; } = string.Empty;
    public DuplicateStatus Status { get; set; } = DuplicateStatus.Open;
    public DateTime DetectedAt { get; set; } = DateTime.UtcNow;
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? Note { get; set; }
}
