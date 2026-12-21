namespace LoanManagement.Api.Models;

public enum LoanStatus
{
    Active,
    Settled,
    Defaulted,
    WrittenOff,
    InArrears,
    DefaultNoticeSent,
    UnderDebtReview,
    Restructured,
    SuspendedByCourt,
    InEnforcement,
    Terminated,
    Closed
}

public class Loan
{
    public int Id { get; set; }
    public string LoanNumber { get; set; } = string.Empty;
    public int LoanApplicationId { get; set; }
    public LoanApplication LoanApplication { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int LoanProductId { get; set; }
    public LoanProduct LoanProduct { get; set; } = null!;

    // Terms are copied from the accepted quotation so later parameter or product changes never alter an existing loan.
    public decimal PrincipalAmount { get; set; }
    // The annual equivalent of the monthly rate, kept for reporting; the monthly rate is what is disclosed.
    public decimal AnnualInterestRate { get; set; }
    public decimal MonthlyInterestRatePercent { get; set; }
    public int TermMonths { get; set; }
    public decimal InitiationFee { get; set; }
    public decimal MonthlyServiceFee { get; set; }
    public decimal InsurancePremium { get; set; }
    public decimal MonthlyInstallment { get; set; }
    public int? QuotationId { get; set; }
    public int? AgreementId { get; set; }

    // The loan this one replaced (top up, refinance), if any. The old loan is closed when this one is created.
    public int? ReplacesLoanId { get; set; }

    // True while the registration gate is in sandbox mode: the loan is a test record and no money moved.
    public bool IsTest { get; set; }

    // The contractual schedule as signed (version 1 of the terms). Payments are replayed against it when a payment is
    // reversed or back dated, so allocation and interest are always recalculated from the same starting point.
    public string ScheduleBaseJson { get; set; } = "[]";

    // Statements are monthly unless a lower frequency (never more than three months) was agreed in writing.
    public int StatementIntervalMonths { get; set; } = 1;
    public DateOnly? StatementFrequencyAgreedOn { get; set; }
    public DateOnly? ClosedOn { get; set; }

    // Set when the loan is paid up and the credit life policy is released (10.10).
    public DateOnly? InsuranceReleasedOn { get; set; }

    // When the debt first became overdue, for prescription (7.7); set while a default episode is open.
    public DateOnly? FirstDefaultDate { get; set; }

    public DateOnly DisbursementDate { get; set; }
    public DateOnly FirstDueDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public LoanStatus Status { get; set; } = LoanStatus.Active;

    // Unpaid amounts across the whole schedule; recalculated from RepaymentSchedule whenever it changes.
    public decimal OutstandingPrincipal { get; set; }
    public decimal OutstandingInterest { get; set; }
    public decimal OutstandingFees { get; set; }
    public decimal TotalOutstanding => OutstandingPrincipal + OutstandingInterest + OutstandingFees;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = [];

    public List<RepaymentSchedule> Schedule { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
    public List<CollectionActivity> CollectionActivities { get; set; } = [];
}
