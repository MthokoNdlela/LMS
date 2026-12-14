using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public enum LendingMode
{
    // New applications, approvals and disbursements are refused. Servicing of existing loans carries on.
    Blocked = 1,

    // Every workflow runs, but money cannot move and every document is watermarked TEST.
    Sandbox = 2,

    // Real lending is allowed.
    Production = 3
}

public record LendingGateResult(
    LendingMode Mode, IReadOnlyList<string> Reasons, RegistrationStatus RegistrationStatus, string? RegistrationNumber)
{
    public bool CanOriginate => Mode != LendingMode.Blocked;
    public bool CanMoveMoney => Mode == LendingMode.Production;
    public bool IsTest => Mode == LendingMode.Sandbox;

    public string Summary => string.Join(" ", Reasons);
}

public interface ILendingGate
{
    Task<LendingGateResult> EvaluateAsync(CancellationToken ct);
}

public class LendingGate(AppDbContext db, IRegulatoryParameters parameters) : ILendingGate
{
    public async Task<LendingGateResult> EvaluateAsync(CancellationToken ct)
    {
        var registration = await db.LendingRegistrations.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == LendingRegistration.SingletonId, ct) ?? new LendingRegistration();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var issues = registration.SandboxMode || registration.EmergencyStop
            ? new List<string>()
            : await parameters.BlockingIssuesAsync(today, ct);

        return Decide(registration, issues);
    }

    // The gate rules in one place, with no database access so they can be tested directly.
    public static LendingGateResult Decide(LendingRegistration registration, IReadOnlyList<string> parameterIssues)
    {
        LendingGateResult Result(LendingMode mode, List<string> why) =>
            new(mode, why, registration.Status, registration.RegistrationNumber);

        var reasons = new List<string>();

        if (registration.EmergencyStop)
            reasons.Add($"The emergency stop is active{(string.IsNullOrWhiteSpace(registration.EmergencyStopReason) ? "." : $": {registration.EmergencyStopReason}")}");
        if (registration.Status == RegistrationStatus.StoppedByRegulator)
            reasons.Add("The National Credit Regulator has ordered the company to stop extending credit.");
        if (reasons.Count > 0) return Result(LendingMode.Blocked, reasons);

        if (registration.SandboxMode)
            return Result(LendingMode.Sandbox, ["Sandbox mode: no money moves and every document is marked TEST."]);

        var registrationAllowsLending = registration.Status switch
        {
            RegistrationStatus.Registered => true,
            RegistrationStatus.Applied => registration.AppliedOverride,
            _ => false
        };

        if (!registrationAllowsLending)
        {
            reasons.Add(registration.Status == RegistrationStatus.Applied
                ? "Registration is only applied for, and no compliance officer override is in place."
                : "The company is not registered as a credit provider.");
        }
        else if (registration.Status == RegistrationStatus.Registered && string.IsNullOrWhiteSpace(registration.RegistrationNumber))
        {
            reasons.Add("The registration number has not been captured.");
        }

        reasons.AddRange(parameterIssues);
        return Result(reasons.Count == 0 ? LendingMode.Production : LendingMode.Blocked, reasons);
    }
}
