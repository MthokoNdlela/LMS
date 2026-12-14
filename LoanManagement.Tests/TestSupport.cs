using LoanManagement.Api.Data;
using LoanManagement.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LoanManagement.Tests;

public class TestUser(int? id = 1, string name = "tester") : ICurrentUser
{
    public int? UserId { get; } = id;
    public string Username { get; } = name;
}

public static class TestDb
{
    public static AppDbContext Create(ICurrentUser? user = null, string? name = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options, user ?? new TestUser());
    }

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
}
