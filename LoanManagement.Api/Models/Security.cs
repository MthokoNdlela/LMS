namespace LoanManagement.Api.Models;

// ---- 10.13 Fraud and document checks, and 10.14 support notes ----

public enum FlagStatus
{
    Open = 1,
    Cleared = 2,
    Confirmed = 3
}

// Something odd about an uploaded document. It is a question for a credit officer, never a decline by itself.
public class DocumentFlag
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int CustomerDocumentId { get; set; }
    public int? LoanApplicationId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public FlagStatus Status { get; set; } = FlagStatus.Open;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

// A fraud rule matched. The application goes to a credit officer; the consumer can explain or correct a mistake.
public class FraudFlag
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int? LoanApplicationId { get; set; }
    public int? OtherCustomerId { get; set; }

    // Where it was found: Submit, BankChange or ContactChange.
    public string Trigger { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Signal { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public FlagStatus Status { get; set; } = FlagStatus.Open;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // The consumer's own note about the flag.
    public string? CorrectionNote { get; set; }
    public DateTime? CorrectionAt { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

// A note by a support agent. Never edited or deleted.
public class SupportNote
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
