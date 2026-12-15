namespace LoanManagement.Api.Services.Nca;

public enum TestResult
{
    Pass = 1,
    Fail = 2,
    InsufficientInformation = 3
}

public record RepaymentHistory(int LatePayments, int MaxDaysInArrears, bool PriorDefaultOrEnforcement)
{
    public static readonly RepaymentHistory None = new(0, 0, false);
}

public record ObligationsData(decimal Amount, bool HasData, string Source);

public record OverIndebtednessInput(
    ObligationsData Obligations, decimal DiscretionaryAfterLoan, RepaymentHistory History);

public record OverIndebtednessOutput(
    TestResult Result, IReadOnlyList<string> ReasonCodes, IReadOnlyList<string> Messages,
    decimal ObligationsUsed, string ObligationsSource);

// Requirement 3.3. Missing obligations data is "insufficient information", never a pass.
public static class OverIndebtednessTest
{
    public const string RuleVersion = "OI-1.0";
    private const int LatePaymentsToRefer = 3;
    private const int DaysInArrearsToRefer = 30;

    // Existing obligations come from the bureau and the customer's declaration, plus our own active loans.
    public static ObligationsData ResolveObligations(decimal? declared, decimal? bureau, decimal ownLedger)
    {
        if (declared is null && bureau is null) return new(ownLedger, false, "None");

        var external = Math.Max(declared ?? 0m, bureau ?? 0m);
        var source = (declared, bureau) switch
        {
            (not null, not null) => "Declaration and bureau",
            (null, not null) => "Bureau",
            _ => "Declaration"
        };
        return new(external + ownLedger, true, ownLedger > 0m ? $"{source} and own ledger" : source);
    }

    public static OverIndebtednessOutput Test(OverIndebtednessInput input)
    {
        var codes = new List<string>();
        var messages = new List<string>();
        var result = TestResult.Pass;

        void Raise(TestResult level, string code, string message)
        {
            codes.Add(code);
            messages.Add(message);
            // Fail outranks insufficient information, which outranks pass.
            if (result == TestResult.Pass || level == TestResult.Fail) result = level;
        }

        if (!input.Obligations.HasData)
            Raise(TestResult.InsufficientInformation, "OBLIGATIONS_DATA_MISSING",
                "There is no bureau or documented information about existing credit obligations.");

        if (input.DiscretionaryAfterLoan < 0m)
            Raise(TestResult.Fail, "OVER_INDEBTED",
                $"After the new loan the consumer would be short by {-input.DiscretionaryAfterLoan:0.00} a month.");

        var h = input.History;
        if (h.PriorDefaultOrEnforcement)
            Raise(TestResult.InsufficientInformation, "PRIOR_DEFAULT", "The consumer has a previous default or enforcement with us.");
        if (h.LatePayments >= LatePaymentsToRefer)
            Raise(TestResult.InsufficientInformation, "REPEATED_LATE_PAYMENTS", $"The consumer paid late {h.LatePayments} times.");
        if (h.MaxDaysInArrears > DaysInArrearsToRefer)
            Raise(TestResult.InsufficientInformation, "LONG_ARREARS", $"The consumer was up to {h.MaxDaysInArrears} days in arrears.");

        return new(result, codes, messages, input.Obligations.Amount, input.Obligations.Source);
    }
}
