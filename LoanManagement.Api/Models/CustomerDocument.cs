namespace LoanManagement.Api.Models;

public enum DocumentType
{
    IdDocument,
    ProofOfAddress,
    ProofOfIncome,
    Payslip,
    BankStatement,
    FinancialStatement,
    Other,
    SignedAgreement,
    PaidUpLetter
}

public enum DocumentStatus
{
    Pending,
    Verified,
    Rejected
}

// The file bytes of an uploaded document live in CustomerDocumentContent, so listing documents never loads them.
// Metadata-only documents (added by staff) have no content row and point at external storage.
public class CustomerDocument
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public DocumentType Type { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string StorageReference { get; set; } = string.Empty;
    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;
    public string? ReviewNotes { get; set; }

    // Set when the file itself was uploaded (requirement 10.3): size, SHA-256 and the malware scan that cleared it.
    public bool HasContent { get; set; }
    public long SizeBytes { get; set; }
    public string? ContentHash { get; set; }
    public string? ScanProvider { get; set; }
    public DateTime? ScannedAt { get; set; }
    public int? LoanApplicationId { get; set; }

    // Gross monthly income shown by an income document, entered by the credit officer who verified it.
    public decimal? DocumentedMonthlyIncome { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewedBy { get; set; }
}
