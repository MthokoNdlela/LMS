namespace LoanManagement.Api.Models;

// Append-only record of important changes, decisions and views of sensitive records. Each entry stores the hash of
// the previous entry, so editing or removing a row breaks the chain and is detected by the verification endpoint.
public class AuditLog
{
    public int Id { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public int? EntityId { get; set; }
    public string? Details { get; set; }

    // Why a sensitive record was viewed or a change was made, where one was given.
    public string? Reason { get; set; }
    public bool IsRead { get; set; }

    public string PreviousHash { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
}
