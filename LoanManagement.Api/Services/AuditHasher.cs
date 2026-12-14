using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services;

public record AuditChainResult(bool IsValid, int Checked, int Unhashed, int? FirstBrokenId, string Message);

// Each audit entry's hash covers its own content plus the previous entry's hash. Changing, inserting or deleting
// an entry therefore changes every hash after it.
public static class AuditHasher
{
    public static string Compute(AuditLog log)
    {
        var canonical = JsonSerializer.Serialize(new object?[]
        {
            log.PreviousHash, log.Timestamp.Ticks, log.UserId, log.Username, log.Action, log.EntityType,
            log.EntityId, log.Details, log.Reason, log.IsRead
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    // Expects the entries ordered by Id. Entries written before hashing existed (empty Hash) are counted and skipped.
    public static AuditChainResult Verify(IEnumerable<AuditLog> ordered)
    {
        var previous = string.Empty;
        var checkedCount = 0;
        var unhashed = 0;

        foreach (var log in ordered)
        {
            if (log.Hash.Length == 0 && previous.Length == 0)
            {
                unhashed++;
                continue;
            }

            checkedCount++;
            if (log.PreviousHash != previous)
                return new(false, checkedCount, unhashed, log.Id, $"Entry {log.Id} does not follow the previous entry; an entry was removed or changed.");
            if (log.Hash != Compute(log))
                return new(false, checkedCount, unhashed, log.Id, $"Entry {log.Id} was changed after it was written.");
            previous = log.Hash;
        }

        return new(true, checkedCount, unhashed, null, "The audit trail is intact.");
    }
}
