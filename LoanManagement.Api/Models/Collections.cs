namespace LoanManagement.Api.Models;

// ---- Default, notices and enforcement (7.1, 7.2) ----

public class DefaultEpisode
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public DateOnly StartDate { get; set; }
    public decimal ArrearsAmount { get; set; }
    public decimal PrincipalAtDefault { get; set; }
    public int BusinessDaysInDefault { get; set; }
    public int CalendarDaysInDefault { get; set; }
    public string Bucket { get; set; } = "1-30";
    public bool UnderRearrangement { get; set; }
    public bool InDuplumReached { get; set; }
    public DateOnly? ClosedOn { get; set; }
    public DateTime LastUpdatedAt { get; set; } = DateTime.UtcNow;
}

public enum Section129Delivery
{
    NotSet = 1,
    RegisteredMail = 2,
    PersonalDelivery = 3
}

public enum NoticeResponse
{
    None = 1,
    AcceptedPlan = 2,
    RejectedProposals = 3
}

public class DefaultNotice
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public int EpisodeId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
    public Section129Delivery Method { get; set; }
    public string Address { get; set; } = string.Empty;

    // Registered mail: the tracking number and the postal service's written confirmation of delivery to the post office.
    public string? TrackingReference { get; set; }
    public string? PostalConfirmation { get; set; }

    // Personal delivery: the adult recipient's name and signature or identifying mark.
    public string? RecipientName { get; set; }
    public string? RecipientMark { get; set; }

    // The date delivery was proved. Until it is set the notice has not been delivered in the way section 129(5) requires.
    public DateOnly? DeliveredOn { get; set; }
    public DateTime? CourtesyEmailAt { get; set; }

    public NoticeResponse Response { get; set; } = NoticeResponse.None;
    public DateOnly? ResponseOn { get; set; }
    public bool? PlanKept { get; set; }
}

public enum EnforcementKind
{
    LegalHandover = 1,
    Summons = 2
}

public class EnforcementRecord
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public EnforcementKind Kind { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = string.Empty;
    public string EligibilityJson { get; set; } = "{}";
    public string? Notes { get; set; }
}

// ---- Debt review (7.3) ----

public enum DebtReviewCaseStatus
{
    Open = 1,
    TerminationNoticeGiven = 2,
    Cleared = 3
}

public enum DebtReviewOutcome
{
    None = 1,
    Form17Point2Rejection = 2,
    VoluntaryPlan = 3,
    ConsentOrder = 4,
    CourtOrder = 5
}

public class DebtReviewCase
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public DateOnly ApplicationDate { get; set; }
    public string CounsellorName { get; set; } = string.Empty;
    public string? CounsellorContact { get; set; }
    public string LoanIdsJson { get; set; } = "[]";
    public DebtReviewCaseStatus Status { get; set; } = DebtReviewCaseStatus.Open;
    public DebtReviewOutcome Outcome { get; set; } = DebtReviewOutcome.None;
    public DateOnly TerminationDecisionDue { get; set; }
    public DateOnly? TerminationNoticeOn { get; set; }
    public DateOnly? ResumedOn { get; set; }
    public DateOnly? OutcomeOn { get; set; }
    public DateOnly? ClearedOn { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = string.Empty;
}

// ---- Court and Tribunal orders (7.5) ----

public enum LegalOrderType
{
    DeclaredRecklessSetAside = 1,
    SuspendedUntil = 2,
    Restructured = 3,
    DeclaredUnlawfulVoid = 4,
    ProvisionSevered = 5
}

public enum LegalOrderStatus
{
    PendingApproval = 1,
    Applied = 2,
    Rejected = 3
}

public class LegalOrder
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public LegalOrderType Type { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public string CopyReference { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public int? RestructureMonths { get; set; }
    public decimal? RestructureRatePercent { get; set; }
    public decimal? RestructureServiceFee { get; set; }
    public LegalOrderStatus Status { get; set; } = LegalOrderStatus.PendingApproval;
    public string RecordedBy { get; set; } = string.Empty;
    public int? RecordedByUserId { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    public string? ApprovedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? EffectJson { get; set; }
}

// ---- State history (7.6) ----

public class LoanStateChange
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public LoanStatus From { get; set; }
    public LoanStatus To { get; set; }
    public string Actor { get; set; } = "system";
    public string? Reason { get; set; }
    public string? Evidence { get; set; }
    public int? ApprovalRequestId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

// ---- Prescription (7.7) ----

public enum PrescriptionEventType
{
    AcknowledgementOfDebt = 1,
    PartPayment = 2,
    SummonsServed = 3,
    Other = 4
}

public class PrescriptionEvent
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public PrescriptionEventType Type { get; set; }
    public DateOnly Date { get; set; }
    public string? Note { get; set; }
    public string RecordedBy { get; set; } = "system";
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
}
