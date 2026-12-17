namespace LoanManagement.Api.Models;

// ---- Marketing (8.1, 8.2) ----

public class MarketingPreference
{
    public int Id { get; set; }
    public int CustomerId { get; set; }

    // Each option is a choice to be excluded. Nothing is ticked for the consumer.
    public bool OptOutTelemarketing { get; set; }
    public bool OptOutListSharing { get; set; }
    public bool OptOutMassMessages { get; set; }
    public bool DeclineLimitIncreases { get; set; }
    public string TextVersion { get; set; } = string.Empty;
    public DateTime ChosenAt { get; set; } = DateTime.UtcNow;
    public string Channel { get; set; } = string.Empty;
    public string ChosenBy { get; set; } = string.Empty;
}

public enum SigningPlace
{
    Remote = 1,
    Branch = 2,
    PrivateDwelling = 3,
    Workplace = 4
}

public enum CommunicationKind
{
    Advertisement = 1,
    Solicitation = 2
}

public enum CommunicationStatus
{
    Draft = 1,
    Approved = 2,
    Retired = 3
}

// An advertisement or solicitation. Its figures come from the live product and pricing, never from typed text.
public class CommunicationItem
{
    public int Id { get; set; }
    public CommunicationKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public int LoanProductId { get; set; }
    public string Channel { get; set; } = "Email";
    public CommunicationStatus Status { get; set; } = CommunicationStatus.Draft;
    public string? PricingHashAtApproval { get; set; }
    public string Author { get; set; } = string.Empty;
    public int? AuthorUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
}

public class CommunicationSend
{
    public int Id { get; set; }
    public int CommunicationItemId { get; set; }
    public int CustomerId { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string RenderedText { get; set; } = string.Empty;
    public string TextHash { get; set; } = string.Empty;
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    public bool Blocked { get; set; }
    public string? BlockedReason { get; set; }
    public string SentBy { get; set; } = string.Empty;
}

// ---- Records and privacy (9.1, 9.2) ----

public class LegalHold
{
    public int Id { get; set; }
    public int? CustomerId { get; set; }
    public int? LoanId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PlacedBy { get; set; } = string.Empty;
    public DateTime PlacedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReleasedAt { get; set; }
    public string? ReleasedBy { get; set; }
}

public enum DeletionStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Executed = 4
}

public class DeletionRequest
{
    public int Id { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public int RecordId { get; set; }
    public int CustomerId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateOnly RetentionEndsOn { get; set; }
    public DeletionStatus Status { get; set; } = DeletionStatus.Pending;
    public string RequestedBy { get; set; } = string.Empty;
    public int? RequestedByUserId { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public string? ApprovedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? Certificate { get; set; }
    public string? CertificateHash { get; set; }
    public DateTime? ExecutedAt { get; set; }
}

public class Disclosure
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Recipient { get; set; } = string.Empty;
    public string LegalBasis { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public class ConsentRecord
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public bool Granted { get; set; }
    public string TextVersion { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public enum AccessRequestStatus
{
    Open = 1,
    Answered = 2
}

public class AccessRequest
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateOnly DueOn { get; set; }
    public AccessRequestStatus Status { get; set; } = AccessRequestStatus.Open;
    public DateTime? AnsweredAt { get; set; }
    public string? BundleHash { get; set; }
    public string HandledBy { get; set; } = string.Empty;
}

// ---- Credit bureau readiness (9.3) ----

public enum BureauEventType
{
    AgreementMade = 1,
    AgreementAmended = 2,
    PaymentMade = 3,
    Default = 4,
    Terminated = 5,
    Settled = 6
}

public enum BureauStatus
{
    Pending = 1,
    Held = 2,
    Submitted = 3,
    Acknowledged = 4
}

public class BureauEvent
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public int CustomerId { get; set; }
    public BureauEventType Type { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public BureauStatus Status { get; set; } = BureauStatus.Pending;
    public bool Immediate { get; set; }
    public DateOnly? MustBeSentBy { get; set; }
    public DateOnly? HeldUntil { get; set; }
    public string? HeldReason { get; set; }
    public DateTime QueuedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SubmittedAt { get; set; }
    public string? Reference { get; set; }
}

public class PreListingNotice
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int LoanId { get; set; }
    public int? BureauEventId { get; set; }
    public string AdverseInformation { get; set; } = string.Empty;
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    public DateOnly HoldUntil { get; set; }
    public DateTime? CopyRequestedAt { get; set; }
    public DateTime? CopySentAt { get; set; }
}

public enum ChallengeOutcome
{
    Pending = 1,
    Upheld = 2,
    Rejected = 3
}

public class BureauChallenge
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int LoanId { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateOnly RaisedOn { get; set; }
    public bool DoNotReport { get; set; } = true;
    public string? EvidenceSearch { get; set; }
    public ChallengeOutcome Outcome { get; set; } = ChallengeOutcome.Pending;
    public DateOnly? ClosedOn { get; set; }
    public string HandledBy { get; set; } = string.Empty;
}

// ---- Complaints (9.4) ----

public enum ComplaintRoute
{
    DirectResolution = 1,
    Ombud = 2,
    ConsumerCourt = 3,
    AlternativeDisputeResolution = 4,
    NationalCreditRegulator = 5,
    Tribunal = 6
}

public enum ComplaintStatus
{
    Open = 1,
    InProgress = 2,
    Resolved = 3,
    Closed = 4
}

public class Complaint
{
    public int Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public string LoanIdsJson { get; set; } = "[]";
    public int? DisputeId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public DateOnly ReceivedOn { get; set; }
    public string Owner { get; set; } = string.Empty;
    public ComplaintStatus Status { get; set; } = ComplaintStatus.Open;
    public ComplaintRoute Route { get; set; } = ComplaintRoute.DirectResolution;
    public string? RouteReference { get; set; }
    public DateOnly? RouteDate { get; set; }
    public DateOnly? ObjectionDueOn { get; set; }
    public DateOnly ResponseDue { get; set; }
    public bool Escalated { get; set; }
    public string? Outcome { get; set; }
    public decimal? Compensation { get; set; }
    public string? RootCause { get; set; }
    public DateOnly? ClosedOn { get; set; }
}

// ---- Compliance monitor (9.5) ----

public enum Severity
{
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}

public enum ExceptionStatus
{
    Open = 1,
    InProgress = 2,
    Resolved = 3
}

public class ComplianceException
{
    public int Id { get; set; }
    public string TestId { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public int? LoanId { get; set; }
    public Severity Severity { get; set; }
    public string NcaSection { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string RecommendedAction { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public ExceptionStatus Status { get; set; } = ExceptionStatus.Open;
    public DateOnly DetectedOn { get; set; }
    public DateOnly DueOn { get; set; }
    public DateOnly LastSeenOn { get; set; }
    public bool Escalated { get; set; }
    public DateOnly? ResolvedOn { get; set; }
    public string? ResolutionNotes { get; set; }
}

public class ComplianceRun
{
    public int Id { get; set; }
    public DateTime RunAt { get; set; } = DateTime.UtcNow;
    public string RunBy { get; set; } = "system";
    public int TestsRun { get; set; }
    public int Findings { get; set; }
    public int Critical { get; set; }
    public int High { get; set; }
    public int Medium { get; set; }
    public int Low { get; set; }
    public int OpenExceptions { get; set; }
}

// ---- Inspection and evidence (9.7) ----

// Every export or bulk report of personal data, with the purpose the person gave. Never edited or deleted.
public class ExportRecord
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public int RowCount { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public string ExportedBy { get; set; } = string.Empty;
    public int? ExportedByUserId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

// The certificate of registration (section 52(1)). Uploads are kept: the current certificate is the latest one.
public class RegistrationCertificate
{
    public int Id { get; set; }
    public string RegistrationNumber { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public byte[] Content { get; set; } = [];
    public long SizeBytes { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public string UploadedBy { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

// A place from which the company conducts its registered activities. The certificate must be displayed at each one.
public class Premises
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateOnly? DisplayConfirmedOn { get; set; }
    public string? DisplayConfirmedBy { get; set; }
    public int? CertificateId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
