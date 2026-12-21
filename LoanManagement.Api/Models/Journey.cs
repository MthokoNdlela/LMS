using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Models;

// ---- 10.3 to 10.7 The consumer's online journey, from application to signed agreement ----

// The bytes of an uploaded document. Kept apart from CustomerDocument so ordinary queries never read file content.
public class CustomerDocumentContent
{
    public int CustomerDocumentId { get; set; }
    public byte[] Content { get; set; } = [];
}

public enum UploadOutcome
{
    Accepted = 1,
    WrongType = 2,
    TooLarge = 3,
    Empty = 4,
    Infected = 5,
    Unscannable = 6,
    NotAllowed = 7
}

// Every upload attempt, accepted or not. A rejected, infected or unscannable file is recorded here and never stored.
public class DocumentUploadAttempt
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int? LoanApplicationId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? ClaimedContentType { get; set; }
    public long SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public UploadOutcome Outcome { get; set; }
    public string? Detail { get; set; }
    public string? ScanProvider { get; set; }
    public int? CustomerDocumentId { get; set; }
    public string UploadedBy { get; set; } = string.Empty;
    public DateTime At { get; set; } = DateTime.UtcNow;
}

// A staff exception to the waiting period after a decline. Used once, for the applicant's next application.
public class ReapplicationWaiver
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string WaivedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UsedAt { get; set; }
    public int? UsedApplicationId { get; set; }
}

// What the consumer was told on the status page, and when. Never edited.
public class OutcomeView
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public string State { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public int? UserId { get; set; }
    public string Channel { get; set; } = "Website";
    public DateTime ViewedAt { get; set; } = DateTime.UtcNow;
}

public enum OfferStatus
{
    Offered = 1,
    Accepted = 2,
    Declined = 3,
    Expired = 4,
    Lapsed = 5
}

// A smaller loan offered when the full amount is not affordable. The figures are the ones the new quotation will carry.
public class LowerAmountOffer
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public OfferStatus Status { get; set; } = OfferStatus.Offered;
    public decimal OriginalAmount { get; set; }
    public decimal OfferedAmount { get; set; }
    public int TermMonths { get; set; }
    public decimal MaxAffordableInstalment { get; set; }
    public decimal MonthlyRatePercent { get; set; }
    public bool IsFirstLoanOfYear { get; set; }
    public decimal InitiationFee { get; set; }
    public decimal ServiceFeePerMonth { get; set; }
    public decimal VatOnFees { get; set; }
    public decimal TotalInterest { get; set; }
    public decimal TotalCostOfCredit { get; set; }
    public decimal TotalRepayable { get; set; }
    public decimal FirstInstalment { get; set; }
    public string Basis { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateOnly ExpiresOn { get; set; }
    public DateTime? RespondedAt { get; set; }
}

public enum InsuranceChoiceKind
{
    Declined = 1,
    LenderPolicy = 2,
    OwnPolicy = 3
}

// The insurance screen (Form 21, and Forms 22 and 23 for the consumer's own policy). One row per quotation; never edited.
public class InsuranceChoice
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public int QuotationId { get; set; }
    public InsuranceChoiceKind Choice { get; set; }
    public InsuranceCover Cover { get; set; }
    public decimal PremiumPerMonth { get; set; }
    public decimal CommissionPerMonth { get; set; }
    public string WordingVersion { get; set; } = string.Empty;
    public string Form21Text { get; set; } = string.Empty;
    public string Form21Hash { get; set; } = string.Empty;
    public string? OwnInsurer { get; set; }
    public string? OwnPolicyNumber { get; set; }
    public decimal? OwnCoverAmount { get; set; }
    public decimal? OwnMonthlyPremium { get; set; }
    public string? Form22Text { get; set; }
    public string? Form23Text { get; set; }
    public string? FormsHash { get; set; }
    public DateTime ChosenAt { get; set; } = DateTime.UtcNow;
    public string ChosenBy { get; set; } = string.Empty;
}

public enum JourneyStep
{
    Marketing = 1
}

// A mandatory website step that has been completed for an application (the marketing options screen).
public class JourneyStepRecord
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public JourneyStep Step { get; set; }
    public string? Detail { get; set; }
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
    public string CompletedBy { get; set; } = string.Empty;
    public string Channel { get; set; } = "Website";
}
