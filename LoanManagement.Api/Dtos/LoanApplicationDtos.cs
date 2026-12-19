using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Dtos;

public class LoanApplicationRequest : IValidatableObject
{
    [Range(1, int.MaxValue)] public int CustomerId { get; set; }
    [Range(1, int.MaxValue)] public int LoanProductId { get; set; }
    [Range(0.01d, 1_000_000_000d)] public decimal RequestedAmount { get; set; }
    [Range(1, 600)] public int TermMonths { get; set; }
    [StringLength(500)] public string? Purpose { get; set; }

    // Financial information for the Regulation 23A assessment.
    public IncomeType IncomeType { get; set; } = IncomeType.Salaried;
    [Range(0d, 1_000_000_000d)] public decimal GrossMonthlyIncome { get; set; }
    public decimal[]? PayPeriodIncomes { get; set; }
    [Range(0d, 1_000_000_000d)] public decimal StatutoryDeductions { get; set; }
    [Range(0d, 1_000_000_000d)] public decimal DeclaredExpenses { get; set; }
    [Range(0d, 1_000_000_000d)] public decimal? DeclaredObligations { get; set; }
    public bool HouseholdShared { get; set; }
    public bool BusinessPurpose { get; set; }
    [Range(0d, 1_000_000_000d)] public decimal? BusinessRevenueEstimate { get; set; }
    [StringLength(1000)] public string? BusinessBasis { get; set; }

    // Declarations (the answers are stored with the version of the question text).
    public bool? DeclaredCourtOrder { get; set; }
    public bool? DeclaredDebtReview { get; set; }
    public bool TruthConfirmed { get; set; }

    // Set for a top up, increase, refinance or consolidation of an existing loan.
    public int? ReplacesLoanId { get; set; }
    public ReplacementKind? ReplacementKind { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (PayPeriodIncomes is { Length: > 0 } && PayPeriodIncomes.Any(p => p < 0))
            yield return new ValidationResult("Pay period income cannot be negative.", [nameof(PayPeriodIncomes)]);
    }
}

public class ApplicationDecisionRequest : IValidatableObject
{
    [Required] public bool? Approved { get; set; }
    [StringLength(1000)] public string? Reason { get; set; }

    // A reason is always required: a manual approval of a referral and a decline both have to be explained.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Reason))
            yield return new ValidationResult("A reason is required.", [nameof(Reason)]);
    }
}

public class AssessRequest
{
    public bool AcceptLowerExpenses { get; set; }
    [StringLength(500)] public string? LowerExpensesReason { get; set; }
    public bool AnnexureACompleted { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
}

public record LoanApplicationResponse(
    int Id, string ApplicationNumber, int CustomerId, string CustomerName, int LoanProductId, string ProductName,
    decimal RequestedAmount, int TermMonths, string? Purpose, ApplicationChannel Channel, ApplicationStatus Status,
    DateTime? SubmittedAt, DateTime? DecidedAt, string? DecidedBy, string? DecisionReason, string? DecisionReasonCode,
    DateTime CreatedAt, int? LoanId, IncomeType IncomeType, decimal GrossMonthlyIncome, IReadOnlyList<decimal>? PayPeriodIncomes,
    decimal StatutoryDeductions, decimal DeclaredExpenses, decimal? DeclaredObligations, bool HouseholdShared,
    bool BusinessPurpose, decimal? BusinessRevenueEstimate, string? BusinessBasis, bool? DeclaredCourtOrder,
    bool? DeclaredDebtReview, bool TruthConfirmed, bool IncomeInconsistent, int? ReplacesLoanId, ReplacementKind? ReplacementKind)
{
    // Expects Customer, LoanProduct and Loan to be loaded.
    public static LoanApplicationResponse From(LoanApplication a) =>
        new(a.Id, a.ApplicationNumber, a.CustomerId, $"{a.Customer.FirstName} {a.Customer.LastName}",
            a.LoanProductId, a.LoanProduct.Name, a.RequestedAmount, a.TermMonths, a.Purpose, a.Channel, a.Status,
            a.SubmittedAt, a.DecidedAt, a.DecidedBy, a.DecisionReason, a.DecisionReasonCode, a.CreatedAt, a.Loan?.Id,
            a.IncomeType, a.GrossMonthlyIncome, EvidenceJson.Read<List<decimal>>(a.PayPeriodIncomesJson),
            a.StatutoryDeductions, a.DeclaredExpenses, a.DeclaredObligations, a.HouseholdShared, a.BusinessPurpose,
            a.BusinessRevenueEstimate, a.BusinessBasis, a.DeclaredCourtOrder, a.DeclaredDebtReview,
            a.TruthConfirmedAt is not null, a.IncomeInconsistent, a.ReplacesLoanId, a.ReplacementKind);
}

public record CalcStepResponse(string Name, decimal Value, string Note);

public record AssessmentResponse(
    int Id, int LoanApplicationId, DateTime AssessedAt, string AssessedBy, string RuleVersion, IncomeType IncomeType,
    decimal GrossIncomeUsed, decimal StatutoryDeductions, decimal DeclaredExpenses, decimal MinimumExpenses,
    decimal ExpensesUsed, decimal ExistingObligations, string ObligationsSource, decimal ProposedInstalment,
    decimal DiscretionaryIncome, decimal DiscretionaryAfterLoan, decimal StressMarginPercent, decimal StressedInstalment,
    decimal StressedDiscretionaryAfterLoan, bool StressPassed, bool AcceptedLowerExpenses, string? LowerExpensesReason,
    bool AnnexureACompleted, AffordabilityResult Result, TestResult OverIndebtedness, string? ReasonCodes, string? Messages,
    int LatePayments, int MaxDaysInArrears, bool PriorDefaultOrEnforcement, int? BureauScore, bool? BureauAdverseListing,
    string? BureauReference, bool BureauIsSimulated, IReadOnlyList<CalcStepResponse> Steps, string? Notes)
{
    public static AssessmentResponse From(AffordabilityAssessment a) =>
        new(a.Id, a.LoanApplicationId, a.AssessedAt, a.AssessedBy, a.RuleVersion, a.IncomeType, a.GrossIncomeUsed,
            a.StatutoryDeductions, a.DeclaredExpenses, a.MinimumExpenses, a.ExpensesUsed, a.ExistingObligations,
            a.ObligationsSource, a.ProposedInstalment, a.DiscretionaryIncome, a.DiscretionaryAfterLoan,
            a.StressMarginPercent, a.StressedInstalment, a.StressedDiscretionaryAfterLoan, a.StressPassed,
            a.AcceptedLowerExpenses, a.LowerExpensesReason, a.AnnexureACompleted, a.Result, a.OverIndebtedness,
            a.ReasonCodes, a.Messages, a.LatePayments, a.MaxDaysInArrears, a.PriorDefaultOrEnforcement, a.BureauScore,
            a.BureauAdverseListing, a.BureauReference, a.BureauIsSimulated,
            EvidenceJson.Read<List<CalcStepResponse>>(a.StepsJson) ?? [], a.Notes);
}

public record DecisionResponse(
    int Id, int LoanApplicationId, DateTime DecidedAt, string DecidedBy, bool IsManual, DecisionOutcome Outcome,
    string RuleVersion, string? DominantReasonCode, string? DominantReason, bool CanOfficerOverride, string? Reason,
    IReadOnlyList<RuleOutcome> Rules)
{
    public static DecisionResponse From(DecisionRecord d) =>
        new(d.Id, d.LoanApplicationId, d.DecidedAt, d.DecidedBy, d.IsManual, d.Outcome, d.RuleVersion,
            d.DominantReasonCode, d.DominantReason, d.CanOfficerOverride, d.Reason,
            EvidenceJson.Read<List<RuleOutcome>>(d.RulesJson) ?? []);
}

public class QuotationRequest
{
    public InsuranceCover Insurance { get; set; } = InsuranceCover.None;
}

public record QuotationResponse(
    int Id, string QuotationNumber, int LoanApplicationId, QuotationStatus Status, DateTime PresentedAt, DateOnly ExpiresOn,
    decimal Principal, int TermMonths, SizeCategory SizeCategory, SubSector SubSector, bool IsFirstLoanOfYear,
    decimal MonthlyRatePercent, decimal AnnualEquivalentPercent, decimal InitiationFee, decimal ServiceFeePerMonth,
    InsuranceCover Insurance, decimal InsurancePremiumPerMonth, decimal VatOnFees, decimal TotalInterest,
    decimal TotalCostOfCredit, decimal TotalRepayable, decimal FirstInstalment, IReadOnlyList<PricingLine> Schedule,
    string Language, string? RegistrationNumber, bool IsTest, DateTime? DeliveredAt, string? DeliveryProof,
    string DocumentText, string DocumentHash, string TemplateVersion, int? ReplacedLoanId, decimal SettlementValue, decimal NetProceeds)
{
    public static QuotationResponse From(Quotation q) =>
        new(q.Id, q.QuotationNumber, q.LoanApplicationId, q.Status, q.PresentedAt, q.ExpiresOn, q.Principal, q.TermMonths,
            q.SizeCategory, q.SubSector, q.IsFirstLoanOfYear, q.MonthlyRatePercent, q.AnnualEquivalentPercent,
            q.InitiationFee, q.ServiceFeePerMonth, q.Insurance, q.InsurancePremiumPerMonth, q.VatOnFees, q.TotalInterest,
            q.TotalCostOfCredit, q.TotalRepayable, q.FirstInstalment,
            EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? [], q.Language, q.RegistrationNumber, q.IsTest,
            q.DeliveredAt, q.DeliveryProof, q.DocumentText, q.DocumentHash, q.TemplateVersion, q.ReplacedLoanId,
            q.SettlementValue, q.NetProceeds);
}

public record UnderstandingResponse(
    int Id, int QuotationId, IReadOnlyList<QuestionView> Questions, bool Completed, bool? Passed, int CorrectCount,
    int QuestionCount, bool? StaffCleared, string? ReviewNote)
{
    public static UnderstandingResponse From(UnderstandingCheck u) =>
        new(u.Id, u.QuotationId, u.CompletedAt is null ? Contracting.QuestionsFor(u) : [], u.CompletedAt is not null,
            u.Passed, u.CorrectCount, u.QuestionCount, u.StaffCleared, u.ReviewNote);
}

public class AnswersRequest
{
    [Required] public int[] Answers { get; set; } = [];
}

public class UnderstandingReviewRequest
{
    [Required] public bool? Clear { get; set; }
    [Required, StringLength(1000)] public string Note { get; set; } = string.Empty;
}

public record AgreementResponse(
    int Id, string AgreementNumber, int LoanApplicationId, int QuotationId, AgreementStatus Status, string Language,
    string TemplateVersion, string DocumentText, string DocumentHash, bool IsTest, SignatureMethod? SignatureMethod,
    DateTime? SignedAt, string? SignedBy, string? SignatureReference, int? LoanId, DateTime CreatedAt,
    SigningPlace? SigningPlace = null, string? SigningLocation = null, ApplicationChannel? OriginationChannel = null,
    string? SigningExceptionReason = null)
{
    public static AgreementResponse From(CreditAgreement a, int? loanId) =>
        new(a.Id, a.AgreementNumber, a.LoanApplicationId, a.QuotationId, a.Status, a.Language, a.TemplateVersion,
            a.DocumentText, a.DocumentHash, a.IsTest, a.SignatureMethod, a.SignedAt, a.SignedBy, a.SignatureReference,
            loanId, a.CreatedAt, a.SigningPlace, a.SigningLocation, a.OriginationChannel, a.SigningExceptionReason);
}

public class SignAgreementRequest
{
    // AdvancedElectronic, or InPersonSimple (staff only). Anything else, such as a tick box, is refused.
    [Required, StringLength(40)] public string Method { get; set; } = string.Empty;
    [StringLength(200)] public string? Location { get; set; }
    [StringLength(200)] public string? Device { get; set; }

    // Where the consumer signed. Defaults to Remote for an electronic signature; required for a signature in person.
    public SigningPlace? Place { get; set; }

    // Staff only: why a signing at a private dwelling or the consumer's workplace is allowed, for example
    // "Consumer asked for the visit on 2026-03-02".
    [StringLength(500)] public string? PrivateDwellingException { get; set; }

    // Website signing: the single-use token from a fresh one-time code (the step-up check).
    [StringLength(200)] public string? StepUpToken { get; set; }
}

public class IdentityVerificationRequest
{
    [Required, StringLength(100)] public string Method { get; set; } = string.Empty;
    [Required] public VerificationResult? Result { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
}

public record IdentityVerificationResponse(
    int Id, int CustomerId, string Method, VerificationResult Result, string VerifiedBy, DateTime VerifiedAt, string? Notes)
{
    public static IdentityVerificationResponse From(IdentityVerification v) =>
        new(v.Id, v.CustomerId, v.Method, v.Result, v.VerifiedBy, v.VerifiedAt, v.Notes);
}

public class DebtReviewRequest
{
    [Required] public DebtReviewStatus? Status { get; set; }
    [Required] public DebtReviewSource? Source { get; set; }
    [Required] public DateOnly? Date { get; set; }
    [StringLength(100)] public string? Reference { get; set; }
}
