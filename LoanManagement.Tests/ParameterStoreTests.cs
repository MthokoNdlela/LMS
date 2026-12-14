using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LoanManagement.Tests;

public class ParameterStoreTests
{
    private static RegulatoryParameter Version(string key, string value, DateOnly from, DateOnly? to = null,
        ParameterStatus status = ParameterStatus.Approved) => new()
    {
        Key = key, Name = key, Category = "Test", ValueType = ParameterValueType.Decimal, Value = value,
        LegalSource = "test", Verification = VerificationStatus.Verified, IsMandatory = true,
        EffectiveFrom = from, EffectiveTo = to, Status = status, ProposedBy = "maker"
    };

    private static async Task<ServiceProvider> SeededServices()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddSingleton<ICurrentUser>(new TestUser());
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
        var provider = services.BuildServiceProvider();
        await DataSeeder.EnsureAsync(provider, NullLogger.Instance);
        return provider;
    }

    [Fact]
    public async Task The_value_in_force_on_the_date_is_returned()
    {
        await using var db = TestDb.Create();
        db.RegulatoryParameters.AddRange(
            Version("k", "5", new DateOnly(2000, 1, 1), new DateOnly(2026, 1, 1)),
            Version("k", "6", new DateOnly(2026, 1, 1)),
            Version("k", "9", new DateOnly(2025, 6, 1), status: ParameterStatus.PendingApproval),
            Version("k", "8", new DateOnly(2025, 6, 1), status: ParameterStatus.Rejected));
        await db.SaveChangesAsync();
        var parameters = new RegulatoryParameters(db);

        Assert.Equal("5", (await parameters.GetAsync("k", new DateOnly(2025, 12, 31), default))!.Value);
        Assert.Equal("6", (await parameters.GetAsync("k", new DateOnly(2026, 1, 1), default))!.Value);
        Assert.Null(await parameters.GetAsync("k", new DateOnly(1999, 12, 31), default));
    }

    [Fact]
    public async Task A_missing_parameter_throws()
    {
        await using var db = TestDb.Create();
        var parameters = new RegulatoryParameters(db);

        await Assert.ThrowsAsync<ParameterMissingException>(() => parameters.GetDecimalAsync("nope", TestDb.Today, default));
    }

    [Fact]
    public async Task Seeding_loads_the_appendix_a_values()
    {
        await using var provider = await SeededServices();
        await using var scope = provider.CreateAsyncScope();
        var parameters = new RegulatoryParameters(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        var today = TestDb.Today;

        Assert.Equal(1050m, await parameters.GetDecimalAsync(ParameterKeys.InitiationAbsoluteCap, today, default));
        Assert.Equal(165m, await parameters.GetDecimalAsync(ParameterKeys.InitiationBase, today, default));
        Assert.Equal(5m, await parameters.GetDecimalAsync(ParameterKeys.InterestFirstLoanMonthly, today, default));
        Assert.Equal(3m, await parameters.GetDecimalAsync(ParameterKeys.InterestSubsequentMonthly, today, default));
        Assert.Equal(60m, await parameters.GetDecimalAsync(ParameterKeys.ServiceFeeMonthlyMax, today, default));
        Assert.Equal(5, await parameters.GetIntAsync(ParameterKeys.QuotationValidityBusinessDays, today, default));
        Assert.Equal(15000m, await parameters.GetDecimalAsync(ParameterKeys.SizeSmallMax, today, default));
        Assert.Equal(250000m, await parameters.GetDecimalAsync(ParameterKeys.SizeLargeMin, today, default));
        Assert.Equal(0m, await parameters.GetDecimalAsync(ParameterKeys.RegistrationThresholdPrincipal, today, default));
    }

    [Fact]
    public async Task Seeding_twice_does_not_duplicate_anything()
    {
        await using var provider = await SeededServices();
        await DataSeeder.EnsureAsync(provider, NullLogger.Instance);

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Equal(DataSeeder.Parameters().Count(), await db.RegulatoryParameters.CountAsync());
        Assert.Equal(1, await db.LendingRegistrations.CountAsync());
        Assert.Equal(5, await db.ComplianceObligations.CountAsync());
    }

    [Fact]
    public void Seed_keys_are_unique()
    {
        var keys = DataSeeder.Parameters().Select(p => p.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public async Task Unconfirmed_and_empty_mandatory_values_block_production_lending()
    {
        await using var provider = await SeededServices();
        await using var scope = provider.CreateAsyncScope();
        var parameters = new RegulatoryParameters(scope.ServiceProvider.GetRequiredService<AppDbContext>());

        var issues = await parameters.BlockingIssuesAsync(TestDb.Today, default);

        Assert.Contains(issues, i => i.Contains("maximum term"));
        Assert.Contains(issues, i => i.Contains("VAT"));
        Assert.Contains(issues, i => i.Contains("Auto approval limit"));
        Assert.DoesNotContain(issues, i => i.Contains("Initiation fee, absolute cap"));
        Assert.DoesNotContain(issues, i => i.Contains("Quotation validity"));
    }

    [Fact]
    public async Task A_mandatory_parameter_with_no_approved_version_blocks_lending()
    {
        await using var db = TestDb.Create();
        db.RegulatoryParameters.Add(Version("k", "1", TestDb.Today.AddDays(5)));
        await db.SaveChangesAsync();

        var issues = await new RegulatoryParameters(db).BlockingIssuesAsync(TestDb.Today, default);

        Assert.Single(issues);
    }

    [Theory]
    [InlineData(ParameterValueType.Decimal, "4.50", true)]
    [InlineData(ParameterValueType.Decimal, "abc", false)]
    [InlineData(ParameterValueType.Integer, "6", true)]
    [InlineData(ParameterValueType.Integer, "6.5", false)]
    [InlineData(ParameterValueType.Boolean, "true", true)]
    [InlineData(ParameterValueType.Boolean, "yes", false)]
    [InlineData(ParameterValueType.Json, "[{\"a\":1}]", true)]
    [InlineData(ParameterValueType.Json, "{oops", false)]
    [InlineData(ParameterValueType.Text, "anything", true)]
    [InlineData(ParameterValueType.Text, "  ", false)]
    public void Values_are_validated_by_type(ParameterValueType type, string value, bool valid) =>
        Assert.Equal(valid, ParameterValues.Validate(type, value) is null);
}
