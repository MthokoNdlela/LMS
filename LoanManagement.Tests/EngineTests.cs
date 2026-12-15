using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Tests;

public static class Fixtures
{
    // The Appendix A starting values.
    public static readonly PricingRules Rules = new(
        FirstLoanMonthlyCapPercent: 5m, SubsequentLoanMonthlyCapPercent: 3m,
        InitiationBase: 165m, InitiationRatePercent: 10m, InitiationThreshold: 1000m, InitiationAbsoluteCap: 1050m,
        InitiationRelativeCapPercent: 15m, ServiceFeeMonthlyMax: 60m, ChargeVat: false, VatRatePercent: 15m,
        CreditLifePer1000: 4.50m, DisabilityPer1000: 1m, ShortTermMaxPrincipal: 8000m, ShortTermMaxTermMonths: 6,
        ProductMaxPrincipal: 8000m, ProductMaxTermMonths: 6);

    public static readonly string ExpenseTableJson =
        "[{\"from\":0,\"to\":800,\"fixed\":0,\"rate\":100},{\"from\":800,\"to\":6250,\"fixed\":800,\"rate\":6.75},{\"from\":6250,\"to\":25000,\"fixed\":1167.88,\"rate\":9},{\"from\":25000,\"to\":50000,\"fixed\":2855.38,\"rate\":8.2},{\"from\":50000,\"to\":null,\"fixed\":4905.38,\"rate\":6.75}]";

    public static readonly IReadOnlyList<ExpenseBand> Bands = MinimumExpenses.Parse(ExpenseTableJson);

    public static PricingRequest Request(decimal principal, int term = 1, bool first = true) =>
        new(principal, term, first, first ? 5m : 3m, 60m, new DateOnly(2025, 3, 3));
}

public class PricingTests
{
    [Theory]
    [InlineData(500, 75.00)]
    [InlineData(1000, 150.00)]
    [InlineData(1100, 165.00)]
    [InlineData(1300, 195.00)]
    [InlineData(2000, 265.00)]
    [InlineData(5000, 565.00)]
    [InlineData(8000, 865.00)]
    public void Initiation_fee_matches_the_appendix_d_table(double principal, double expected) =>
        Assert.Equal((decimal)expected, PricingEngine.MaxInitiationFee((decimal)principal, Fixtures.Rules));

    [Fact]
    public void Initiation_fee_never_passes_the_absolute_cap()
    {
        var rules = Fixtures.Rules with { InitiationRelativeCapPercent = 100m };
        Assert.Equal(1050m, PricingEngine.MaxInitiationFee(50_000m, rules));
    }

    [Fact]
    public void First_loan_of_R2000_for_a_month_costs_at_most_425_excluding_vat()
    {
        var result = PricingEngine.Compute(Fixtures.Request(2000m), Fixtures.Rules);

        Assert.True(result.IsCompliant);
        Assert.Equal(100m, result.TotalInterest);
        Assert.Equal(265m, result.InitiationFee);
        Assert.Equal(60m, result.ServiceFeeTotal);
        Assert.Equal(425m, result.TotalCostOfCredit);
        Assert.Equal(2425m, result.TotalRepayable);
    }

    [Fact]
    public void Later_loan_of_R2000_in_the_year_costs_at_most_385()
    {
        var result = PricingEngine.Compute(Fixtures.Request(2000m, first: false), Fixtures.Rules);

        Assert.Equal(60m, result.TotalInterest);
        Assert.Equal(385m, result.TotalCostOfCredit);
    }

    [Fact]
    public void First_loan_of_R8000_costs_1325_and_vat_is_added_only_when_switched_on()
    {
        var plain = PricingEngine.Compute(Fixtures.Request(8000m), Fixtures.Rules);
        var withVat = PricingEngine.Compute(Fixtures.Request(8000m), Fixtures.Rules with { ChargeVat = true });

        Assert.Equal(400m, plain.TotalInterest);
        Assert.Equal(865m, plain.InitiationFee);
        Assert.Equal(1325m, plain.TotalCostOfCredit);
        Assert.Equal(0m, plain.VatOnFees);
        Assert.Equal(138.75m, withVat.VatOnFees);
        Assert.Equal(1463.75m, withVat.TotalCostOfCredit);
    }

    [Fact]
    public void Vat_example_for_R2000_matches_the_appendix()
    {
        var rules = Fixtures.Rules with { ChargeVat = true };

        Assert.Equal(473.75m, PricingEngine.Compute(Fixtures.Request(2000m), rules).TotalCostOfCredit);
        Assert.Equal(433.75m, PricingEngine.Compute(Fixtures.Request(2000m, first: false), rules).TotalCostOfCredit);
    }

    [Theory]
    [InlineData(2000, 0, 0)]
    [InlineData(8000, 1, 36.00)]
    [InlineData(8000, 2, 44.00)]
    public void Credit_life_cap_per_R1000(double principal, int cover, double expected) =>
        Assert.Equal((decimal)expected, PricingEngine.MaxInsurancePerMonth((decimal)principal, (InsuranceCover)cover, Fixtures.Rules));

    [Fact]
    public void A_loan_of_8000_01_is_blocked()
    {
        var result = PricingEngine.Compute(Fixtures.Request(8000.01m), Fixtures.Rules);

        Assert.False(result.IsCompliant);
        Assert.Contains(result.Breaches, b => b.Code == "PRINCIPAL_ABOVE_LIMIT");
    }

    [Fact]
    public void A_loan_of_exactly_8000_and_six_months_is_allowed() =>
        Assert.True(PricingEngine.Compute(Fixtures.Request(8000m, 6), Fixtures.Rules).IsCompliant);

    [Fact]
    public void A_term_of_six_months_and_one_day_is_blocked_by_the_month_limit()
    {
        var result = PricingEngine.Compute(Fixtures.Request(2000m, 7), Fixtures.Rules);

        Assert.Contains(result.Breaches, b => b.Code == "TERM_ABOVE_LIMIT");
    }

    [Fact]
    public void A_second_loan_in_the_year_priced_at_five_percent_is_refused()
    {
        var request = Fixtures.Request(2000m, first: false) with { MonthlyRatePercent = 5m };

        Assert.Contains(PricingEngine.Compute(request, Fixtures.Rules).Breaches, b => b.Code == "RATE_ABOVE_CAP");
    }

    [Fact]
    public void Each_fee_above_its_cap_is_refused()
    {
        var request = Fixtures.Request(2000m) with { InitiationFee = 300m, ServiceFeePerMonth = 61m };
        var codes = PricingEngine.Compute(request, Fixtures.Rules).Breaches.Select(b => b.Code).ToList();

        Assert.Contains("INITIATION_FEE_ABOVE_CAP", codes);
        Assert.Contains("SERVICE_FEE_ABOVE_CAP", codes);
    }

    [Fact]
    public void Insurance_above_the_cap_is_refused()
    {
        var request = Fixtures.Request(8000m) with { Insurance = InsuranceCover.Life, InsurancePremiumPerMonth = 36.01m };

        Assert.Contains(PricingEngine.Compute(request, Fixtures.Rules).Breaches, b => b.Code == "INSURANCE_ABOVE_CAP");
    }

    [Fact]
    public void A_replacement_agreement_carries_no_initiation_fee()
    {
        var free = PricingEngine.Compute(Fixtures.Request(2000m) with { IsReplacement = true }, Fixtures.Rules);
        var charged = PricingEngine.Compute(Fixtures.Request(2000m) with { IsReplacement = true, InitiationFee = 100m }, Fixtures.Rules);

        Assert.Equal(0m, free.InitiationFee);
        Assert.True(free.IsCompliant);
        Assert.Contains(charged.Breaches, b => b.Code == "INITIATION_ON_REPLACEMENT");
    }

    [Fact]
    public void The_schedule_adds_up_to_the_total_repayable_and_repays_the_principal_exactly()
    {
        var result = PricingEngine.Compute(
            Fixtures.Request(5000m, 6) with { Insurance = InsuranceCover.Life }, Fixtures.Rules with { ChargeVat = true });

        Assert.Equal(6, result.Schedule.Count);
        Assert.Equal(5000m, result.Schedule.Sum(l => l.Principal));
        Assert.Equal(result.TotalRepayable, result.Schedule.Sum(l => l.Total));
        Assert.Equal(result.InitiationFee, result.Schedule.Sum(l => l.InitiationFee));
        Assert.All(result.Schedule, l => Assert.True(l.Principal > 0m));
    }

    [Fact]
    public void The_monthly_rate_is_disclosed_with_an_annual_equivalent_for_reporting()
    {
        var result = PricingEngine.Compute(Fixtures.Request(2000m, 3), Fixtures.Rules);

        Assert.Equal(5m, result.MonthlyRatePercent);
        Assert.Equal(79.59m, result.AnnualEquivalentPercent);
    }
}

public class MinimumExpenseTests
{
    [Theory]
    [InlineData(800, 800.00)]
    [InlineData(2000, 881.00)]
    [InlineData(6250, 1167.88)]
    [InlineData(8000, 1325.38)]
    [InlineData(10000, 1505.38)]
    [InlineData(25000, 2855.38)]
    [InlineData(50000, 4905.38)]
    public void Table_1_matches_the_appendix_d_examples(double income, double expected) =>
        Assert.Equal((decimal)expected, MinimumExpenses.Calculate((decimal)income, Fixtures.Bands));

    [Theory]
    [InlineData(0.01, 0.01)]
    [InlineData(800.01, 800.00)]
    [InlineData(6250.01, 1167.88)]
    [InlineData(25000.01, 2855.38)]
    [InlineData(50000.01, 4905.38)]
    public void Band_boundaries_use_the_next_band_above_the_limit(double income, double expected) =>
        Assert.Equal((decimal)expected, MinimumExpenses.Calculate((decimal)income, Fixtures.Bands));

    [Fact]
    public void No_income_means_no_minimum() => Assert.Equal(0m, MinimumExpenses.Calculate(0m, Fixtures.Bands));

    [Fact]
    public void Each_band_starts_where_the_previous_band_ends()
    {
        foreach (var upper in new[] { 800m, 6250m, 25000m, 50000m })
        {
            var atLimit = MinimumExpenses.Calculate(upper, Fixtures.Bands);
            var justAbove = MinimumExpenses.Calculate(upper + 0.01m, Fixtures.Bands);
            Assert.True(justAbove - atLimit < 0.02m);
        }
    }
}

public class AffordabilityTests
{
    private static AffordabilityInput Input(
        decimal gross = 10_000m, decimal expenses = 3_000m, decimal obligations = 500m, decimal instalment = 1_000m) => new(
        IncomeType.Salaried, gross, null, 1_000m, expenses, obligations, instalment, 10m,
        false, null, false, false, null, null);

    [Fact]
    public void Discretionary_income_is_gross_less_deductions_expenses_and_obligations()
    {
        var result = AffordabilityEngine.Assess(Input(), Fixtures.Bands);

        Assert.Equal(AffordabilityResult.Pass, result.Result);
        Assert.Equal(1505.38m, result.MinimumExpenses);
        Assert.Equal(3000m, result.ExpensesUsed);
        Assert.Equal(5500m, result.DiscretionaryIncome);
        Assert.Equal(4500m, result.DiscretionaryAfterLoan);
        Assert.NotEmpty(result.Steps);
    }

    [Fact]
    public void The_higher_of_declared_and_minimum_expenses_is_used()
    {
        var result = AffordabilityEngine.Assess(Input(expenses: 500m), Fixtures.Bands);

        Assert.Equal(1505.38m, result.ExpensesUsed);
    }

    [Fact]
    public void Lower_expenses_need_the_questionnaire_and_a_reason()
    {
        var withoutEvidence = AffordabilityEngine.Assess(Input(expenses: 500m) with { AcceptLowerExpenses = true }, Fixtures.Bands);
        var withEvidence = AffordabilityEngine.Assess(
            Input(expenses: 500m) with { AcceptLowerExpenses = true, AnnexureACompleted = true, LowerExpensesReason = "Lives with family" },
            Fixtures.Bands);

        Assert.Equal(AffordabilityResult.Refer, withoutEvidence.Result);
        Assert.Contains("LOWER_EXPENSES_NOT_EVIDENCED", withoutEvidence.ReasonCodes);
        Assert.Equal(500m, withEvidence.ExpensesUsed);
    }

    [Fact]
    public void An_instalment_above_discretionary_income_fails()
    {
        var result = AffordabilityEngine.Assess(Input(instalment: 6_000m), Fixtures.Bands);

        Assert.Equal(AffordabilityResult.Fail, result.Result);
        Assert.Contains("AFFORDABILITY_FAIL", result.ReasonCodes);
    }

    [Fact]
    public void Passing_only_without_the_stress_margin_is_a_referral()
    {
        var result = AffordabilityEngine.Assess(Input(instalment: 5_200m), Fixtures.Bands);

        Assert.Equal(AffordabilityResult.Refer, result.Result);
        Assert.False(result.StressPassed);
    }

    [Fact]
    public void Varying_income_is_averaged_over_the_pay_periods()
    {
        var result = AffordabilityEngine.Assess(Input() with { PayPeriodIncomes = [8_000m, 10_000m, 12_000m] }, Fixtures.Bands);

        Assert.Equal(10_000m, result.GrossIncomeUsed);
    }

    [Fact]
    public void Fewer_than_three_pay_periods_is_referred()
    {
        var result = AffordabilityEngine.Assess(Input() with { PayPeriodIncomes = [8_000m, 10_000m] }, Fixtures.Bands);

        Assert.Contains("INCOME_PERIODS_TOO_FEW", result.ReasonCodes);
    }

    [Fact]
    public void A_business_loan_needs_a_revenue_estimate_and_basis()
    {
        var missing = AffordabilityEngine.Assess(Input() with { BusinessPurpose = true }, Fixtures.Bands);
        var given = AffordabilityEngine.Assess(
            Input() with { BusinessPurpose = true, BusinessRevenueEstimate = 20_000m, BusinessBasis = "Existing customers" }, Fixtures.Bands);

        Assert.Contains("BUSINESS_VIABILITY_MISSING", missing.ReasonCodes);
        Assert.DoesNotContain("BUSINESS_VIABILITY_MISSING", given.ReasonCodes);
    }

    [Fact]
    public void No_income_fails() =>
        Assert.Contains("NO_INCOME", AffordabilityEngine.Assess(Input(gross: 0m), Fixtures.Bands).ReasonCodes);

    [Theory]
    [InlineData(IncomeType.Salaried, 3, 0, 0, 0, true)]
    [InlineData(IncomeType.Salaried, 2, 2, 0, 0, false)]
    [InlineData(IncomeType.Salaried, 0, 3, 0, 0, true)]
    [InlineData(IncomeType.NonSalaried, 0, 0, 3, 0, true)]
    [InlineData(IncomeType.NonSalaried, 3, 0, 0, 0, false)]
    [InlineData(IncomeType.SelfEmployed, 0, 3, 0, 0, true)]
    [InlineData(IncomeType.SelfEmployed, 0, 0, 0, 1, true)]
    [InlineData(IncomeType.SelfEmployed, 5, 2, 5, 0, false)]
    public void Income_evidence_depends_on_the_type_of_income(
        IncomeType type, int payslips, int months, int proofs, int statements, bool complete) =>
        Assert.Equal(complete, IncomeEvidenceRules.Check(type, new IncomeEvidence(payslips, months, proofs, statements)).Complete);
}

public class OverIndebtednessTests
{
    private static OverIndebtednessInput Input(ObligationsData? obligations = null, decimal after = 1000m, RepaymentHistory? history = null) =>
        new(obligations ?? new(500m, true, "Declaration"), after, history ?? RepaymentHistory.None);

    [Fact]
    public void Missing_obligations_data_is_never_a_pass()
    {
        var result = OverIndebtednessTest.Test(Input(OverIndebtednessTest.ResolveObligations(null, null, 0m)));

        Assert.Equal(TestResult.InsufficientInformation, result.Result);
        Assert.Contains("OBLIGATIONS_DATA_MISSING", result.ReasonCodes);
    }

    [Fact]
    public void Obligations_combine_the_higher_external_figure_with_our_own_ledger()
    {
        var data = OverIndebtednessTest.ResolveObligations(400m, 700m, 250m);

        Assert.Equal(950m, data.Amount);
        Assert.True(data.HasData);
    }

    [Fact]
    public void A_clean_applicant_passes() => Assert.Equal(TestResult.Pass, OverIndebtednessTest.Test(Input()).Result);

    [Fact]
    public void A_shortfall_after_the_loan_fails() =>
        Assert.Equal(TestResult.Fail, OverIndebtednessTest.Test(Input(after: -1m)).Result);

    [Theory]
    [InlineData(3, 0, false)]
    [InlineData(0, 31, false)]
    [InlineData(0, 0, true)]
    public void Repayment_history_can_make_the_result_insufficient(int late, int days, bool prior)
    {
        var result = OverIndebtednessTest.Test(Input(history: new RepaymentHistory(late, days, prior)));

        Assert.Equal(TestResult.InsufficientInformation, result.Result);
    }
}

public class IdentityNumberTests
{
    private static readonly DateOnly Today = new(2025, 6, 1);

    [Fact]
    public void A_valid_number_gives_the_date_of_birth()
    {
        var info = SaIdNumber.Parse("9001015000085", Today);

        Assert.True(info.IsValid);
        Assert.Equal(new DateOnly(1990, 1, 1), info.DateOfBirth);
        Assert.True(info.IsCitizen);
    }

    [Fact]
    public void A_leap_day_of_birth_is_accepted() =>
        Assert.Equal(new DateOnly(2000, 2, 29), SaIdNumber.Parse("0002295000083", Today).DateOfBirth);

    [Fact]
    public void A_future_two_digit_year_means_the_last_century() =>
        Assert.Equal(new DateOnly(1926, 1, 1), SaIdNumber.Parse("2601015000089", Today).DateOfBirth);

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("90010150000AB")]
    [InlineData("9001015000086")]
    public void Malformed_or_failing_numbers_are_rejected(string id) => Assert.False(SaIdNumber.Parse(id, Today).IsValid);

    [Fact]
    public void An_impossible_date_is_rejected() => Assert.False(SaIdNumber.Parse("9002305000089", Today).IsValid);

    [Theory]
    [InlineData("2007-07-17", "2025-07-18", true)]
    [InlineData("2007-07-18", "2025-07-18", true)]
    [InlineData("2007-07-19", "2025-07-18", false)]
    [InlineData("2008-02-29", "2026-02-28", false)]
    [InlineData("2008-02-29", "2026-03-01", true)]
    public void Someone_turning_18_on_the_application_date_is_an_adult(string dateOfBirth, string applicationDate, bool adult) =>
        Assert.Equal(adult, SaIdNumber.IsAdult(DateOnly.Parse(dateOfBirth), DateOnly.Parse(applicationDate)));

    [Fact]
    public void Age_is_calculated_on_the_birthday()
    {
        var dob = new DateOnly(2007, 7, 18);

        Assert.Equal(17, SaIdNumber.AgeOn(dob, new DateOnly(2025, 7, 17)));
        Assert.Equal(18, SaIdNumber.AgeOn(dob, new DateOnly(2025, 7, 18)));
    }
}
