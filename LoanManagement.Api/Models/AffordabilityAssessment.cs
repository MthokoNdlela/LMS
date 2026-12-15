using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Models;

// One Regulation 23A assessment of one application: every input, every calculation step and the result.
// An application can be reassessed; the latest row counts and earlier rows are kept as evidence.
public class AffordabilityAssessment
{
    public int Id { get; set; }
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;

    public DateTime AssessedAt { get; set; } = DateTime.UtcNow;
    public string AssessedBy { get; set; } = "system";
    public string RuleVersion { get; set; } = string.Empty;

    public IncomeType IncomeType { get; set; }
    public decimal GrossIncomeUsed { get; set; }
    public decimal StatutoryDeductions { get; set; }
    public decimal DeclaredExpenses { get; set; }
    public decimal MinimumExpenses { get; set; }
    public decimal ExpensesUsed { get; set; }
    public decimal ExistingObligations { get; set; }
    public string ObligationsSource { get; set; } = string.Empty;
    public decimal ProposedInstalment { get; set; }
    public decimal DiscretionaryIncome { get; set; }
    public decimal DiscretionaryAfterLoan { get; set; }
    public decimal StressMarginPercent { get; set; }
    public decimal StressedInstalment { get; set; }
    public decimal StressedDiscretionaryAfterLoan { get; set; }
    public bool StressPassed { get; set; }

    public bool AcceptedLowerExpenses { get; set; }
    public string? LowerExpensesReason { get; set; }
    public bool AnnexureACompleted { get; set; }

    public AffordabilityResult Result { get; set; }
    public TestResult OverIndebtedness { get; set; }
    public string? ReasonCodes { get; set; }
    public string? Messages { get; set; }

    public int LatePayments { get; set; }
    public int MaxDaysInArrears { get; set; }
    public bool PriorDefaultOrEnforcement { get; set; }

    public int? BureauScore { get; set; }
    public bool? BureauAdverseListing { get; set; }
    public string? BureauReference { get; set; }
    public bool BureauIsSimulated { get; set; }

    public string StepsJson { get; set; } = "[]";
    public string InputJson { get; set; } = "{}";
    public string? Notes { get; set; }
}
