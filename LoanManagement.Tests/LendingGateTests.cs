using LoanManagement.Api.Models;
using LoanManagement.Api.Services;

namespace LoanManagement.Tests;

public class LendingGateTests
{
    private static readonly string[] NoIssues = [];

    private static LendingRegistration Production(RegistrationStatus status = RegistrationStatus.Registered) => new()
    {
        Status = status, RegistrationNumber = "NCRCP0000", SandboxMode = false
    };

    [Fact]
    public void A_new_installation_runs_in_the_sandbox()
    {
        var result = LendingGate.Decide(new LendingRegistration(), NoIssues);

        Assert.Equal(LendingMode.Sandbox, result.Mode);
        Assert.True(result.CanOriginate);
        Assert.True(result.IsTest);
        Assert.False(result.CanMoveMoney);
    }

    [Fact]
    public void An_unregistered_company_cannot_lend_in_production()
    {
        var registration = Production(RegistrationStatus.NotApplied);

        var result = LendingGate.Decide(registration, NoIssues);

        Assert.Equal(LendingMode.Blocked, result.Mode);
        Assert.False(result.CanOriginate);
        Assert.Contains("not registered", result.Summary);
    }

    [Fact]
    public void Applied_status_does_not_unlock_lending_without_the_override()
    {
        var result = LendingGate.Decide(Production(RegistrationStatus.Applied), NoIssues);

        Assert.Equal(LendingMode.Blocked, result.Mode);
    }

    [Fact]
    public void Applied_status_with_the_override_allows_lending()
    {
        var registration = Production(RegistrationStatus.Applied);
        registration.AppliedOverride = true;

        Assert.Equal(LendingMode.Production, LendingGate.Decide(registration, NoIssues).Mode);
    }

    [Fact]
    public void A_registered_company_with_confirmed_parameters_can_lend()
    {
        var result = LendingGate.Decide(Production(), NoIssues);

        Assert.Equal(LendingMode.Production, result.Mode);
        Assert.True(result.CanMoveMoney);
        Assert.False(result.IsTest);
    }

    [Fact]
    public void Registered_without_a_number_is_blocked()
    {
        var registration = Production();
        registration.RegistrationNumber = null;

        Assert.Equal(LendingMode.Blocked, LendingGate.Decide(registration, NoIssues).Mode);
    }

    [Fact]
    public void Unconfirmed_parameters_block_production_lending()
    {
        var result = LendingGate.Decide(Production(), ["Product limit, maximum term (assumed): the value must still be confirmed."]);

        Assert.Equal(LendingMode.Blocked, result.Mode);
        Assert.Contains("maximum term", result.Summary);
    }

    [Fact]
    public void The_emergency_stop_blocks_new_lending_even_in_the_sandbox()
    {
        var registration = new LendingRegistration { EmergencyStop = true, EmergencyStopReason = "Regulator query" };

        var result = LendingGate.Decide(registration, NoIssues);

        Assert.Equal(LendingMode.Blocked, result.Mode);
        Assert.Contains("Regulator query", result.Summary);
    }

    [Fact]
    public void A_regulator_stop_blocks_new_lending()
    {
        var registration = Production(RegistrationStatus.StoppedByRegulator);
        registration.AppliedOverride = true;

        var result = LendingGate.Decide(registration, NoIssues);

        Assert.Equal(LendingMode.Blocked, result.Mode);
        Assert.Contains("stop extending credit", result.Summary);
    }

    [Fact]
    public void The_sandbox_never_moves_money_even_when_registered()
    {
        var registration = Production();
        registration.SandboxMode = true;

        var result = LendingGate.Decide(registration, NoIssues);

        Assert.Equal(LendingMode.Sandbox, result.Mode);
        Assert.False(result.CanMoveMoney);
    }
}
