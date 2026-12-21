using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Models;

// ---- Model governance (3.5) ----

public enum ModelStatus
{
    Draft = 1,
    Approved = 2,
    Retired = 3
}

public enum ModelRole
{
    Champion = 1,
    Challenger = 2
}

// An immutable version of a scoring model. A change is always a new version; only the approval fields move.
public class ScoringModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; }
    public ModelStatus Status { get; set; } = ModelStatus.Draft;
    public ModelRole Role { get; set; } = ModelRole.Challenger;
    public string VariablesJson { get; set; } = "[]";
    public decimal BaseScore { get; set; }
    public decimal CutOff { get; set; }
    public string? Notes { get; set; }
    public string TestResultsJson { get; set; } = "{}";
    public string Author { get; set; } = string.Empty;
    public int? AuthorUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? Approver { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateOnly? EffectiveFrom { get; set; }

    public string Label => $"{Name} v{Version}";
}

// A challenger's result for a live application, recorded without touching the live decision.
public class ChallengerRun
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public int ScoringModelId { get; set; }
    public ScoringModel ScoringModel { get; set; } = null!;
    public decimal Score { get; set; }
    public bool WouldApprove { get; set; }
    public DecisionOutcome LiveOutcome { get; set; }
    public DateTime RunAt { get; set; } = DateTime.UtcNow;
}

// ---- Template library (5.2, 5.3) ----

public enum TemplateType
{
    Quotation = 1,
    Agreement = 2,
    ReasonLetter = 3,
    PaymentReminder = 4,
    ArrearsMessage = 5
}

public enum TemplateStatus
{
    Draft = 1,
    Approved = 2,
    Retired = 3
}

// A versioned document template. Body text is immutable once created; a change is a new version.
public class DocumentTemplate
{
    public int Id { get; set; }
    public TemplateType Type { get; set; }
    public string Language { get; set; } = "en";
    public int Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public TemplateStatus Status { get; set; } = TemplateStatus.Draft;
    public DateOnly? EffectiveFrom { get; set; }
    public string ClauseScanJson { get; set; } = "[]";
    public string? PlainLanguageJson { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public int? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

// ---- Delivery and correspondence (5.5) ----

public class DeliveryRecord
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int? LoanApplicationId { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public int DocumentId { get; set; }
    public string DocumentHash { get; set; } = string.Empty;
    public DeliveryChannel Channel { get; set; }
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    public string Proof { get; set; } = string.Empty;
    public string SentBy { get; set; } = "system";
    public bool IsReplacementCopy { get; set; }
}

public enum AddressSource
{
    Agreement = 1,
    WrittenRequest = 2,
    Email = 3
}

// The address for legal notices: the one in the agreement, or the latest the consumer gave in writing or by email.
public class NoticeAddress
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Address { get; set; } = string.Empty;
    public AddressSource Source { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    public string RecordedBy { get; set; } = string.Empty;
}

// ---- Reasons for refusal (3.7) ----

public enum ReasonRequestStatus
{
    Open = 1,
    LetterReady = 2,
    Delivered = 3
}

public class ReasonRequest
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public string RequestedVia { get; set; } = string.Empty;
    public DateOnly DueOn { get; set; }
    public ReasonRequestStatus Status { get; set; } = ReasonRequestStatus.Open;
    public string? DominantReasonCode { get; set; }
    public string? LetterText { get; set; }
    public string? LetterHash { get; set; }
    public string? TemplateVersion { get; set; }
    public DateTime? LetterAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DeliveryChannel? DeliveredVia { get; set; }
    public string? DeliveryProof { get; set; }
    public string? HandledBy { get; set; }
}
