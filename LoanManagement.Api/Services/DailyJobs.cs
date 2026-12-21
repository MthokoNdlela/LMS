using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Services;

public class JobOptions
{
    public const string Section = "Jobs";

    // Off by default. When on, the daily work runs once a day at the hour below (UTC).
    public bool Enabled { get; set; }
    public int HourUtc { get; set; } = 2;
}

// Runs the default check, the statements that are due, the bureau queue and the compliance tests once a day.
public class DailyJobs(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<JobOptions> options, ILogger<DailyJobs> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            var next = now.Date.AddHours(options.Value.HourUtc);
            if (next <= now) next = next.AddDays(1);
            try { await Task.Delay(next - now, stoppingToken); }
            catch (OperationCanceledException) { return; }

            try { await RunOnceAsync(DateOnly.FromDateTime(DateTime.UtcNow), stoppingToken); }
            catch (Exception ex) { log.LogError(ex, "The daily jobs failed."); }
        }
    }

    public async Task RunOnceAsync(DateOnly asOf, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var s = scope.ServiceProvider;
        var defaults = await s.GetRequiredService<CollectionsService>().RunDailyAsync(asOf, ct);
        var statements = await s.GetRequiredService<StatementService>().RunDueAsync(asOf, ct);
        var bureau = await s.GetRequiredService<BureauService>().SubmitDueAsync(asOf, ct);
        var reminders = await s.GetRequiredService<ReminderService>().RunAsync(asOf, ct);
        var run = await s.GetRequiredService<ComplianceMonitor>().RunAsync(asOf, ct);
        log.LogInformation("Daily jobs: {Defaults}; {Issued} statements; {Bureau} bureau updates; {Reminders} reminders and arrears messages sent; {Findings} findings.",
            defaults, statements.Issued, bureau, reminders.Sent, run.Findings);
    }
}
