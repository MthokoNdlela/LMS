using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Models;

// ---- Ledger (6.1) ----

public enum LedgerType
{
    Disbursement = 1,
    Interest = 2,
    ServiceFee = 3,
    InitiationFee = 4,
    InsurancePremium = 5,
    VatOnFees = 6,
    DefaultAdminCharge = 7,
    CollectionCost = 8,
    PaymentInterest = 9,
    PaymentFees = 10,
    PaymentPrincipal = 11
}

public enum LedgerComponent
{
    Principal = 1,
    Interest = 2,
    Fees = 3
}

public enum LedgerDirection
{
    Debit = 1,
    Credit = 2
}

// An append-only entry on a loan account. Money is in integer cents. A correction is a new entry that reverses an
// earlier one; nothing is ever updated or deleted. Entries are chained by hash so that tampering is detected.
public class LedgerEntry
{
    public long Id { get; set; }
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public LedgerType Type { get; set; }
    public LedgerComponent Component { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCents { get; set; }

    // The date the entry takes effect: when a debit was incurred, or when a payment was received.
    public DateOnly ValueDate { get; set; }
    public DateTime PostingDate { get; set; } = DateTime.UtcNow;
    public string PostedBy { get; set; } = "system";
    public string Reference { get; set; } = string.Empty;
    public long? ReversesEntryId { get; set; }
    public int? PaymentId { get; set; }
    public int? InstallmentNumber { get; set; }
    public string PreviousHash { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;

    public long SignedCents => Direction == LedgerDirection.Debit ? AmountCents : -AmountCents;
}

// ---- Statements (6.4, 6.5, 6.6) ----

public class Statement
{
    public int Id { get; set; }
    public string StatementNumber { get; set; } = string.Empty;
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long OpeningCents { get; set; }
    public long ClosingCents { get; set; }
    public decimal ArrearsAmount { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
    public string TemplateVersion { get; set; } = string.Empty;
    public bool IsDuplicate { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeliveredAt { get; set; }
    public DeliveryChannel? DeliveredVia { get; set; }
    public string? DeliveryProof { get; set; }
}

public enum RequestChannel
{
    Phone = 1,
    Email = 2,
    Post = 3,
    InPerson = 4,
    Website = 5
}

public enum BalanceRequestStatus
{
    Open = 1,
    Delivered = 2,
    NotRequired = 3
}

public class BalanceRequest
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public RequestChannel Channel { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public bool Oral { get; set; }
    public string? CallNote { get; set; }
    public DateOnly DueOn { get; set; }
    public BalanceRequestStatus Status { get; set; } = BalanceRequestStatus.Open;
    public string? Text { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string? DeliveryProof { get; set; }
    public bool StaffOverride { get; set; }
    public string? Note { get; set; }
    public string HandledBy { get; set; } = string.Empty;
}

public enum QuoteStatus
{
    Open = 1,
    Honoured = 2,
    Expired = 3,
    Superseded = 4
}

// A settlement statement. The figure is locked for five business days after it is delivered.
public class SettlementQuote
{
    public int Id { get; set; }
    public string QuoteNumber { get; set; } = string.Empty;
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateOnly DueBy { get; set; }
    public DateOnly SettlementDate { get; set; }
    public long PrincipalCents { get; set; }
    public long InterestCents { get; set; }
    public long FeesCents { get; set; }
    public long TotalCents { get; set; }
    public QuoteStatus Status { get; set; } = QuoteStatus.Open;
    public DateTime? DeliveredAt { get; set; }
    public string? DeliveryProof { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
}

// ---- Disputes (6.7) ----

public enum DisputeStatus
{
    Open = 1,
    Answered = 2,
    AlternativeDisputeResolution = 3,
    Tribunal = 4,
    Closed = 5
}

public class Dispute
{
    public int Id { get; set; }
    public string DisputeNumber { get; set; } = string.Empty;
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public DateOnly ReceivedOn { get; set; }
    public RequestChannel Channel { get; set; }
    public string Reasons { get; set; } = string.Empty;
    public string? Attachments { get; set; }
    public string EntryIdsJson { get; set; } = "[]";
    public decimal DisputedAmount { get; set; }
    public DisputeStatus Status { get; set; } = DisputeStatus.Open;
    public DateOnly ResponseDue { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public bool? EntryWasWrong { get; set; }
    public string? ResponseText { get; set; }
    public string? Outcome { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string HandledBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool BlocksEnforcement => Status != DisputeStatus.Closed;
}

// ---- Changes to the agreement (6.8) ----

public enum ChangeKind
{
    ConsumerFavourable = 1,
    Agreed = 2,
    Unilateral = 3
}

public enum ChangeSubject
{
    InterestRate = 1,
    ServiceFee = 2,
    FeeMethod = 3,
    ShortenTerm = 4,
    ExtendTerm = 5,
    ReduceInstalment = 6,
    Other = 7
}

public enum ChangeStatus
{
    Blocked = 1,
    NoticeScheduled = 2,
    Effective = 3,
    AwaitingSignature = 4,
    Signed = 5,
    Cancelled = 6
}

public class ChangeRequest
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public ChangeKind Kind { get; set; }
    public ChangeSubject Subject { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal? OldValue { get; set; }
    public decimal? NewValue { get; set; }
    public bool VariableRateLoan { get; set; }
    public ChangeStatus Status { get; set; }
    public string? BlockedReason { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public string RequestedBy { get; set; } = string.Empty;
    public DateTime? NoticeDeliveredAt { get; set; }
    public DateOnly? EarliestEffective { get; set; }
    public DateOnly? EffectiveOn { get; set; }
    public DateOnly? AmendedAgreementDueBy { get; set; }
    public DateTime? AmendedAgreementDeliveredAt { get; set; }
    public string? NoticeText { get; set; }
    public int? TermVersionId { get; set; }
}

// Every set of terms a loan has had. The original is version 1 and is kept for reference.
public class LoanTermVersion
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public int Version { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public string Source { get; set; } = string.Empty;
    public string ScheduleJson { get; set; } = "[]";
    public decimal MonthlyRatePercent { get; set; }
    public decimal MonthlyServiceFee { get; set; }
    public int TermMonths { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = string.Empty;
}

// ---- Rights exercised (6.9) ----

public class RightsFlag
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Customer Customer { get; set; } = null!;
    public int? LoanId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
    public int? SourceId { get; set; }
    public DateOnly SetOn { get; set; }
    public DateOnly ActiveUntil { get; set; }
}

public enum AdverseActionType
{
    LimitReduction = 1,
    FeeChange = 2,
    TermChange = 3,
    CollectionsEscalation = 4,
    LegalHandover = 5,
    Suspension = 6,
    Termination = 7,
    Default = 8
}

public enum AdverseActionStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Executed = 4
}

public class AdverseActionRequest
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;
    public AdverseActionType Action { get; set; }
    public string Description { get; set; } = string.Empty;
    public AdverseActionStatus Status { get; set; } = AdverseActionStatus.Pending;
    public string RequestedBy { get; set; } = string.Empty;
    public int? RequestedByUserId { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public string? IndependentReason { get; set; }
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? TargetStatus { get; set; }
}

// ---- Debit orders (6.3) ----

public enum AuthorisationStatus
{
    Active = 1,
    CancelledByConsumer = 2,
    StoppedByStaff = 3
}

public class PaymentAuthorisation
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Customer Customer { get; set; } = null!;
    public int LoanId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Loan Loan { get; set; } = null!;

    // Only a masked reference to the named account is kept; the full number lives with the bank adapter.
    public string BankName { get; set; } = string.Empty;
    public string AccountHolder { get; set; } = string.Empty;
    public string AccountMasked { get; set; } = string.Empty;
    public string AccountToken { get; set; } = string.Empty;

    // The obligation(s) covered: the instalments of this loan, each for the amount due, never more than MaxAmount.
    public decimal MaxAmount { get; set; }
    public bool FormulaIsAmountDue { get; set; } = true;
    public string PermittedDays { get; set; } = string.Empty;
    public string ConsentEvidence { get; set; } = string.Empty;

    // Set when the consumer agreed on the website (10.8): the verified account used, the wording shown and when.
    public int? BankAccountId { get; set; }
    public string? ConsentWordingVersion { get; set; }
    public string? ConsentWordingText { get; set; }
    public DateTime? ConsentedAt { get; set; }
    public DateOnly? ReducedToWritingOn { get; set; }
    public DateTime? Form27SentAt { get; set; }
    public string? Form27Proof { get; set; }
    public AuthorisationStatus Status { get; set; } = AuthorisationStatus.Active;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    public string? EndedReason { get; set; }
}

public class CollectionItem
{
    public int Id { get; set; }
    public DateOnly CollectionDate { get; set; }
    public int AuthorisationId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public PaymentAuthorisation Authorisation { get; set; } = null!;
    public int LoanId { get; set; }
    public decimal Amount { get; set; }
    public string AccountToken { get; set; } = string.Empty;
    public bool Allowed { get; set; }
    public string? BlockedReason { get; set; }
    public string FileName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ---- Staff work items ----

public enum TaskKind
{
    Refund = 1,
    DebtReviewTerminationDecision = 2,
    Other = 3,
    PayoutFailed = 4,
    PaymentReview = 5
}

public class StaffTask
{
    public int Id { get; set; }
    public TaskKind Kind { get; set; }
    public int? LoanId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Details { get; set; }
    public decimal? Amount { get; set; }
    public DateOnly DueOn { get; set; }
    public bool Done { get; set; }
    public string? DoneBy { get; set; }
    public DateTime? DoneAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
