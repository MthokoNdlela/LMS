using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Models;

public enum EmploymentStatus
{
    Employed = 1,
    SelfEmployed = 2,
    Unemployed = 3,
    Other = 4
}

public enum DeliveryChannel
{
    Email = 1,
    Sms = 2,
    Post = 3,
    InPerson = 4,
    WebPage = 5
}

public enum DebtReviewStatus
{
    None = 1,
    Applied = 2,
    UnderReview = 3,
    Rearranged = 4,
    Cleared = 5
}

public enum DebtReviewSource
{
    CustomerDeclaration = 1,
    Form17Point1Notice = 2,
    Form17Point2Notice = 3,
    BureauData = 4,
    CourtOrder = 5,
    Form19Clearance = 6
}

public enum ApplicationChannel
{
    Staff = 1,
    Website = 2,
    Telephone = 3,
    Mobile = 4,
    Ussd = 5,
    WhatsApp = 6
}

public enum VerificationResult
{
    Passed = 1,
    Failed = 2
}

// Proof of identification only: a copy or a check result. There is deliberately no field for holding an
// original identity document, bank card or PIN (section 90(2)).
public class IdentityVerification
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Method { get; set; } = string.Empty;
    public VerificationResult Result { get; set; }
    public string VerifiedBy { get; set; } = string.Empty;
    public DateTime VerifiedAt { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
}

// Every decision on an application, automatic or manual. Rows are never edited; a new decision is a new row.
public class DecisionRecord
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public DateTime DecidedAt { get; set; } = DateTime.UtcNow;
    public string DecidedBy { get; set; } = "system";
    public bool IsManual { get; set; }
    public DecisionOutcome Outcome { get; set; }
    public string RuleVersion { get; set; } = string.Empty;
    public string? DominantReasonCode { get; set; }
    public string? DominantReason { get; set; }
    public bool CanOfficerOverride { get; set; }
    public string? Reason { get; set; }
    public string? ModelVersion { get; set; }
    public decimal? ModelScore { get; set; }
    public string RulesJson { get; set; } = "[]";
    public string InputJson { get; set; } = "{}";
    public int? AffordabilityAssessmentId { get; set; }
}

public enum QuotationStatus
{
    Open = 1,
    Accepted = 2,
    Expired = 3,
    Superseded = 4
}

// The pre-agreement statement and quotation (Form 20). The price is locked for five business days.
public class Quotation
{
    public int Id { get; set; }
    public string QuotationNumber { get; set; } = string.Empty;
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public QuotationStatus Status { get; set; } = QuotationStatus.Open;

    public DateTime PresentedAt { get; set; } = DateTime.UtcNow;
    public DateOnly ExpiresOn { get; set; }
    public DateOnly StartDate { get; set; }

    public decimal Principal { get; set; }
    public int TermMonths { get; set; }
    public SizeCategory SizeCategory { get; set; }
    public SubSector SubSector { get; set; }
    public bool IsFirstLoanOfYear { get; set; }
    public decimal MonthlyRatePercent { get; set; }
    public decimal AnnualEquivalentPercent { get; set; }
    public decimal InitiationFee { get; set; }
    public decimal ServiceFeePerMonth { get; set; }
    public InsuranceCover Insurance { get; set; }
    public decimal InsurancePremiumPerMonth { get; set; }
    public decimal VatOnFees { get; set; }
    public decimal TotalInterest { get; set; }
    public decimal TotalCostOfCredit { get; set; }
    public decimal TotalRepayable { get; set; }
    public decimal FirstInstalment { get; set; }
    public string ScheduleJson { get; set; } = "[]";
    public string PricingRuleVersion { get; set; } = string.Empty;
    public string RulesSnapshotJson { get; set; } = "{}";
    public string TemplateVersion { get; set; } = string.Empty;

    // For a replacement agreement: what the replaced loan costs to settle, shown separately from the new money.
    public int? ReplacedLoanId { get; set; }
    public decimal SettlementValue { get; set; }
    public decimal NetProceeds { get; set; }

    public string Language { get; set; } = "en";
    public string? RegistrationNumber { get; set; }
    public bool IsTest { get; set; }

    public DateTime? DeliveredAt { get; set; }
    public DeliveryChannel? DeliveredVia { get; set; }
    public string? DeliveryProof { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public string DocumentText { get; set; } = string.Empty;
    public string DocumentHash { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;

    // Requirement 10.5: when the consumer opened, read in full and explicitly accepted the quotation on the website.
    // Accepting is not signing: the agreement is still made only after the understanding step and the signature.
    public DateTime? OpenedAt { get; set; }
    public DateTime? ViewedInFullAt { get; set; }
    public DateTime? ConsumerAcceptedAt { get; set; }

    // A hash of every price figure when the quotation was issued, so a changed price can be detected.
    public string PriceHash { get; set; } = string.Empty;
}

// The consumer understanding step (requirement 3.4).
public class UnderstandingCheck
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public int QuotationId { get; set; }
    public Quotation Quotation { get; set; } = null!;
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string QuestionsJson { get; set; } = "[]";
    public string? AnswersJson { get; set; }
    public int QuestionCount { get; set; }
    public int CorrectCount { get; set; }
    public int? TimeTakenSeconds { get; set; }
    public bool? Passed { get; set; }

    // Set when a staff member has explained the loan after a failed check and recorded the outcome.
    public bool? StaffCleared { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

public enum AgreementStatus
{
    AwaitingSignature = 1,
    Signed = 2,
    Cancelled = 3
}

public enum SignatureMethod
{
    AdvancedElectronic = 1,
    InPersonSimple = 2
}

public class CreditAgreement
{
    public int Id { get; set; }
    public string AgreementNumber { get; set; } = string.Empty;
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public int QuotationId { get; set; }
    public Quotation Quotation { get; set; } = null!;
    public AgreementStatus Status { get; set; } = AgreementStatus.AwaitingSignature;

    public string Language { get; set; } = "en";
    public string TemplateVersion { get; set; } = string.Empty;
    public string DocumentText { get; set; } = string.Empty;
    public string DocumentHash { get; set; } = string.Empty;
    public string ClauseScanJson { get; set; } = "[]";
    public bool IsTest { get; set; }

    public SignatureMethod? SignatureMethod { get; set; }
    public DateTime? SignedAt { get; set; }
    public string? SignedBy { get; set; }
    public string? SignatureReference { get; set; }
    public string? EvidenceJson { get; set; }

    // Section 74 and Regulation 58: where the agreement was concluded and how the consumer came to us.
    public SigningPlace? SigningPlace { get; set; }
    public string? SigningLocation { get; set; }
    public ApplicationChannel? OriginationChannel { get; set; }

    // Set only when a staff member recorded why a signing at a private dwelling or workplace was allowed.
    public string? SigningExceptionReason { get; set; }
    public string? SigningExceptionBy { get; set; }

    // Requirement 10.7: the consumer opened every section of the agreement before the Sign button was available.
    public DateTime? ViewedInFullAt { get; set; }
    public int SectionsViewed { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = string.Empty;
}
