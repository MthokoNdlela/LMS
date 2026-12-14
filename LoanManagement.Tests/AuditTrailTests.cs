using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class AuditTrailTests
{
    private static List<AuditLog> Chain(int count)
    {
        var logs = new List<AuditLog>();
        var previous = string.Empty;
        for (var i = 1; i <= count; i++)
        {
            var log = new AuditLog
            {
                Id = i, Timestamp = new DateTime(2025, 1, 1, 8, 0, i, DateTimeKind.Utc), UserId = 1, Username = "tester",
                Action = "Thing.Changed", EntityType = "Thing", EntityId = i, Details = $"change {i}", PreviousHash = previous
            };
            log.Hash = AuditHasher.Compute(log);
            previous = log.Hash;
            logs.Add(log);
        }
        return logs;
    }

    [Fact]
    public void An_untouched_chain_verifies()
    {
        var result = AuditHasher.Verify(Chain(5));

        Assert.True(result.IsValid);
        Assert.Equal(5, result.Checked);
    }

    [Fact]
    public void Editing_an_entry_is_detected()
    {
        var logs = Chain(5);
        logs[2].Details = "something else";

        var result = AuditHasher.Verify(logs);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.FirstBrokenId);
    }

    [Fact]
    public void Removing_an_entry_is_detected()
    {
        var logs = Chain(5);
        logs.RemoveAt(2);

        var result = AuditHasher.Verify(logs);

        Assert.False(result.IsValid);
        Assert.Equal(4, result.FirstBrokenId);
    }

    [Fact]
    public void Entries_from_before_hashing_are_skipped()
    {
        var logs = new List<AuditLog> { new() { Id = 1, Action = "Old" } };
        logs.AddRange(Chain(2).Select(l => { l.Id += 1; return l; }));

        var result = AuditHasher.Verify(logs);

        Assert.True(result.IsValid);
        Assert.Equal(1, result.Unhashed);
    }

    [Fact]
    public async Task Saved_audit_entries_form_a_valid_chain_and_record_reads()
    {
        await using var db = TestDb.Create();
        var product = new LoanProduct { Name = "P" };
        db.LoanProducts.Add(product);
        db.Audit("LoanProduct.Created", product, "P");
        await db.SaveChangesAsync();

        db.AuditRead("Customer", 42, "support call");
        await db.SaveChangesAsync();

        var logs = await db.AuditLogs.AsNoTracking().OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.True(AuditHasher.Verify(logs).IsValid);
        Assert.Equal(logs[0].Hash, logs[1].PreviousHash);
        Assert.Equal(product.Id, logs[0].EntityId);
        Assert.True(logs[1].IsRead);
        Assert.Equal(42, logs[1].EntityId);
        Assert.Equal("support call", logs[1].Reason);
        Assert.Equal("tester", logs[1].Username);
    }

    [Fact]
    public async Task Audit_entries_cannot_be_edited_or_deleted()
    {
        await using var db = TestDb.Create();
        db.AuditRead("Customer", 1);
        await db.SaveChangesAsync();

        var log = await db.AuditLogs.FirstAsync();
        log.Details = "tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        db.Entry(log).State = EntityState.Unchanged;
        db.AuditLogs.Remove(log);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
