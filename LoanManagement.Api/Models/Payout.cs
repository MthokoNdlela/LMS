namespace LoanManagement.Api.Models;

// ---- 10.8 Bank account verification, debit order authority and disbursement ----

public enum BankAccountType
{
    Cheque = 1,
    Savings = 2,
    Transmission = 3
}

public enum BankVerificationStatus
{
    Pending = 1,
    Verified = 2,
    Failed = 3
}

// The consumer's own bank account. The full number is never stored: only the masked form for display and a hash that
// is used to match the same account elsewhere (the same approach as a debit order authority).
public class BankAccount
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string BankName { get; set; } = string.Empty;
    public string BranchCode { get; set; } = string.Empty;
    public BankAccountType AccountType { get; set; }
    public string HolderName { get; set; } = string.Empty;
    public string AccountMasked { get; set; } = string.Empty;
    public string AccountToken { get; set; } = string.Empty;

    public BankVerificationStatus Status { get; set; } = BankVerificationStatus.Pending;
    public DateTime? VerifiedAt { get; set; }
    public string? AdapterName { get; set; }
    public string? AdapterReference { get; set; }
    public bool VerifiedInTestMode { get; set; }
    public string? FailureReason { get; set; }

    // Only the newest account is current. Changing the details adds a new row; the old one is kept for the record.
    public bool IsCurrent { get; set; } = true;
    public DateTime? SupersededAt { get; set; }
    public string SubmittedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum PayoutStatus
{
    Pending = 1,
    Paid = 2,
    Failed = 3,
    Retrying = 4
}

// The payment of the loan to the consumer. There is at most one per loan, so a loan can never be paid out twice.
public class Payout
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int CustomerId { get; set; }
    public int BankAccountId { get; set; }
    public string AccountMasked { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public PayoutStatus Status { get; set; } = PayoutStatus.Pending;
    public int AttemptCount { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string? GatewayReference { get; set; }
    public string? FailureReason { get; set; }

    // True while the system is in test mode: nothing was really paid.
    public bool IsTest { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? ConfirmationSentAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

public enum RepaymentMethodChoice
{
    DebitOrder = 1,
    OnlinePayment = 2
}

// When a debit order is optional the consumer says how they will repay. Each choice is a new row and is never edited.
public class RepaymentChoiceRecord
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public int CustomerId { get; set; }
    public RepaymentMethodChoice Choice { get; set; }
    public string WordingVersion { get; set; } = string.Empty;
    public string WordingText { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
}

// ---- 10.10 Online payments ----

public enum OnlinePaymentMethod
{
    InstantEft = 1,
    Card = 2
}

public enum OnlinePaymentStatus
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3,
    Reversed = 4,

    // The gateway reported success but the money could not be applied or did not match. Staff must look at it.
    NeedsReview = 5
}

// One attempt by the consumer to pay through the gateway. The gateway reference is unique, so the same result
// arriving twice can never be posted twice.
public class OnlinePayment
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int CustomerId { get; set; }
    public decimal Amount { get; set; }
    public OnlinePaymentMethod Method { get; set; }
    public OnlinePaymentStatus Status { get; set; } = OnlinePaymentStatus.Pending;
    public string GatewayReference { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public bool IsSettlement { get; set; }
    public int? SettlementQuoteId { get; set; }
    public int? PaymentId { get; set; }
    public decimal InterestAllocated { get; set; }
    public decimal FeesAllocated { get; set; }
    public decimal PrincipalAllocated { get; set; }
    public string? FailureReason { get; set; }
    public bool IsTest { get; set; }
    public string InitiatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public DateTime? ReversedAt { get; set; }
}
