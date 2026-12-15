using System.Text.Json;

namespace LoanManagement.Api.Services.Nca;

public record ExpenseBand(decimal From, decimal? To, decimal Fixed, decimal Rate);

public enum IncomeType
{
    Salaried = 1,
    NonSalaried = 2,
    SelfEmployed = 3
}

public enum AffordabilityResult
{
    Pass = 1,
    Refer = 2,
    Fail = 3
}

public record AffordabilityInput(
    IncomeType IncomeType,
    decimal GrossMonthlyIncome,
    // Income for each pay period when it varies materially; the average over at least three periods is used.
    IReadOnlyList<decimal>? PayPeriodIncomes,
    decimal StatutoryDeductions,
    decimal DeclaredExpenses,
    decimal ExistingObligations,
    decimal ProposedInstalment,
    decimal StressMarginPercent,
    bool AcceptLowerExpenses,
    string? LowerExpensesReason,
    bool AnnexureACompleted,
    bool BusinessPurpose,
    decimal? BusinessRevenueEstimate,
    string? BusinessBasis);

public record CalcStep(string Name, decimal Value, string Note);

public record AffordabilityOutput(
    AffordabilityResult Result,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<string> Messages,
    decimal GrossIncomeUsed,
    decimal MinimumExpenses,
    decimal ExpensesUsed,
    decimal DiscretionaryIncome,
    decimal DiscretionaryAfterLoan,
    decimal StressedInstalment,
    decimal StressedDiscretionaryAfterLoan,
    bool StressPassed,
    IReadOnlyList<CalcStep> Steps);

public static class MinimumExpenses
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // Parses the parameter value. Rates are percentages, for example 6.75.
    public static List<ExpenseBand> Parse(string json)
    {
        var rows = JsonSerializer.Deserialize<List<Row>>(json, Json) ?? [];
        return rows.Select(r => new ExpenseBand(r.From, r.To, r.Fixed, r.Rate)).OrderBy(b => b.From).ToList();
    }

    // Regulation 23A Table 1: the band's fixed amount plus a percentage of the income above the band's lower limit.
    // A band covers income above its lower limit up to and including its upper limit.
    public static decimal Calculate(decimal grossIncome, IReadOnlyList<ExpenseBand> bands)
    {
        if (bands.Count == 0) throw new InvalidOperationException("The minimum expenses table is empty.");
        if (grossIncome <= 0m) return 0m;

        var band = bands.LastOrDefault(b => grossIncome > b.From) ?? bands[0];
        return Math.Round(band.Fixed + band.Rate / 100m * (grossIncome - band.From), 2, MidpointRounding.AwayFromZero);
    }

    private record Row(decimal From, decimal? To, decimal Fixed, decimal Rate);
}

public static class AffordabilityEngine
{
    public const string RuleVersion = "R23A-1.0";

    public static AffordabilityOutput Assess(AffordabilityInput input, IReadOnlyList<ExpenseBand> bands)
    {
        var steps = new List<CalcStep>();
        var codes = new List<string>();
        var messages = new List<string>();
        var result = AffordabilityResult.Pass;

        void Raise(AffordabilityResult level, string code, string message)
        {
            codes.Add(code);
            messages.Add(message);
            if (level > result) result = level;
        }

        // Income: where it varies materially, average at least three pay periods.
        var gross = input.GrossMonthlyIncome;
        if (input.PayPeriodIncomes is { Count: > 0 } periods)
        {
            if (periods.Count < 3)
                Raise(AffordabilityResult.Refer, "INCOME_PERIODS_TOO_FEW", "Income that varies must be averaged over at least three pay periods.");
            else
                gross = Math.Round(periods.Average(), 2, MidpointRounding.AwayFromZero);
            steps.Add(new("Average income over pay periods", gross, $"{periods.Count} periods"));
        }
        steps.Add(new("Gross monthly income", gross, "Excludes money held in trust"));

        var minimum = MinimumExpenses.Calculate(gross, bands);
        steps.Add(new("Minimum monthly expenses (Table 1)", minimum, "Band fixed amount plus a percentage of the income above the band"));

        var used = Math.Max(input.DeclaredExpenses, minimum);
        if (input.DeclaredExpenses < minimum)
        {
            if (input.AcceptLowerExpenses && input.AnnexureACompleted && !string.IsNullOrWhiteSpace(input.LowerExpensesReason))
            {
                used = input.DeclaredExpenses;
                steps.Add(new("Lower declared expenses accepted", used, $"Exceptional: {input.LowerExpensesReason}"));
            }
            else if (input.AcceptLowerExpenses)
            {
                Raise(AffordabilityResult.Refer, "LOWER_EXPENSES_NOT_EVIDENCED",
                    "Lower expenses can only be accepted with the Annexure A questionnaire and a recorded reason.");
            }
        }
        steps.Add(new("Expenses used", used, input.DeclaredExpenses >= minimum ? "Declared expenses are at or above the minimum" : "The higher of declared and minimum"));
        steps.Add(new("Statutory deductions", input.StatutoryDeductions, ""));
        steps.Add(new("Existing credit obligations", input.ExistingObligations, "Bureau data, declaration and our own ledger"));

        var discretionary = Math.Round(gross - input.StatutoryDeductions - used - input.ExistingObligations, 2);
        steps.Add(new("Discretionary income", discretionary, "Gross income less deductions, expenses and obligations"));
        steps.Add(new("Proposed instalment", input.ProposedInstalment, "From the quotation"));

        var afterLoan = Math.Round(discretionary - input.ProposedInstalment, 2);
        steps.Add(new("Discretionary income after the loan", afterLoan, ""));

        var stressed = Math.Round(input.ProposedInstalment * (1m + input.StressMarginPercent / 100m), 2);
        var stressedAfter = Math.Round(discretionary - stressed, 2);
        var stressPassed = stressedAfter >= 0m;
        steps.Add(new($"Stress case (+{input.StressMarginPercent:0.##}% instalment)", stressedAfter, $"Stressed instalment {stressed:0.00}"));

        if (gross <= 0m) Raise(AffordabilityResult.Fail, "NO_INCOME", "No gross income was declared.");
        if (afterLoan < 0m)
            Raise(AffordabilityResult.Fail, "AFFORDABILITY_FAIL",
                $"The instalment of {input.ProposedInstalment:0.00} is more than the discretionary income of {discretionary:0.00}.");
        else if (!stressPassed)
            Raise(AffordabilityResult.Refer, "STRESS_FAIL",
                $"Under the stress case the instalment would be {stressed:0.00}, more than the discretionary income of {discretionary:0.00}.");

        if (input.BusinessPurpose && (input.BusinessRevenueEstimate is null or <= 0m || string.IsNullOrWhiteSpace(input.BusinessBasis)))
            Raise(AffordabilityResult.Refer, "BUSINESS_VIABILITY_MISSING",
                "A business loan needs an estimate of future revenue and a reasonable basis for its success.");

        return new AffordabilityOutput(result, codes, messages, gross, minimum, used, discretionary, afterLoan,
            stressed, stressedAfter, stressPassed, steps);
    }
}

public record IncomeEvidence(int Payslips, int BankStatementMonths, int ProofsOfIncome, int FinancialStatements);

public static class IncomeEvidenceRules
{
    // Regulation 23A: the evidence that has to back each kind of income (requirement 3.2).
    public static (bool Complete, string Message) Check(IncomeType type, IncomeEvidence e, int requiredCount = 3) => type switch
    {
        IncomeType.Salaried => e.Payslips >= requiredCount || e.BankStatementMonths >= requiredCount
            ? (true, "")
            : (false, $"A salaried applicant needs {requiredCount} payslips or bank statements showing {requiredCount} salary deposits."),
        IncomeType.NonSalaried => e.ProofsOfIncome >= requiredCount || e.BankStatementMonths >= requiredCount
            ? (true, "")
            : (false, $"An applicant without a salary needs {requiredCount} proofs of income or {requiredCount} months of bank statements."),
        _ => e.BankStatementMonths >= requiredCount || e.FinancialStatements >= 1
            ? (true, "")
            : (false, $"A self-employed applicant needs {requiredCount} months of bank statements or the latest financial statements.")
    };
}
