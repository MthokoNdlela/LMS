using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Models;

public enum ApplicationStatus
{
    Draft,
    Submitted,
    UnderReview,
    Approved,
    Declined,
    Withdrawn
}

public enum ReplacementKind
{
    TopUp = 1,
    Increase = 2,
    Refinance = 3,
    Consolidation = 4
}

public class LoanApplication
{
    public int Id { get; set; }
    public string ApplicationNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int LoanProductId { get; set; }
    public LoanProduct LoanProduct { get; set; } = null!;
    public decimal RequestedAmount { get; set; }
    public int TermMonths { get; set; }
    public string? Purpose { get; set; }
    public ApplicationChannel Channel { get; set; } = ApplicationChannel.Staff;
    public ApplicationStatus Status { get; set; } = ApplicationStatus.Draft;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecidedBy { get; set; }
    public string? DecisionReason { get; set; }
    public string? DecisionReasonCode { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Declarations (requirements 2.1, 2.3, 2.2): the answers are kept with the version of the question text.
    public bool? DeclaredCourtOrder { get; set; }
    public bool? DeclaredDebtReview { get; set; }
    public string? DeclarationVersion { get; set; }
    public DateTime? DeclarationsAt { get; set; }
    public DateTime? TruthConfirmedAt { get; set; }

    // Financial information for the Regulation 23A assessment.
    public IncomeType IncomeType { get; set; } = IncomeType.Salaried;
    public decimal GrossMonthlyIncome { get; set; }
    public string? PayPeriodIncomesJson { get; set; }
    public decimal StatutoryDeductions { get; set; }
    public decimal DeclaredExpenses { get; set; }
    public decimal? DeclaredObligations { get; set; }
    public bool HouseholdShared { get; set; }
    public bool BusinessPurpose { get; set; }
    public decimal? BusinessRevenueEstimate { get; set; }
    public string? BusinessBasis { get; set; }

    // Set when declared income and documented income differ by more than the tolerance.
    public bool IncomeInconsistent { get; set; }

    // Requirement 10.3: how a website application was made. Staff-made applications leave these empty.
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }

    // A hash of the address and browser the application was made from. Used only to spot the same device on different people.
    public string? DeviceHash { get; set; }
    public DateTime? LastSavedAt { get; set; }
    public int LastStep { get; set; }
    public string? SubmissionKey { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public bool? DeclaredAdultCapacity { get; set; }

    // Set for a top up, increase, refinance or consolidation. The new agreement replaces this loan.
    public int? ReplacesLoanId { get; set; }
    public ReplacementKind? ReplacementKind { get; set; }

    public List<AffordabilityAssessment> Assessments { get; set; } = [];
    public List<DecisionRecord> Decisions { get; set; } = [];
    public List<Quotation> Quotations { get; set; } = [];
    public Loan? Loan { get; set; }
}
