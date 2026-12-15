using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Tests;

public class DecisionEngineTests
{
    private static DecisionInput Clean() => new(
        GateOpen: true, GateReason: "", IsNaturalPerson: true, AgeYears: 30, CourtOrderDeclared: false,
        DebtReviewActive: false, Identity: IdentityStatus.Verified, AssessmentExists: true, Principal: 2000m, TermMonths: 3,
        MaxPrincipal: 8000m, MaxTermMonths: 6, Affordability: AffordabilityResult.Pass, OverIndebtedness: TestResult.Pass,
        Understanding: UnderstandingState.Passed, DataComplete: true, DataMessage: "", IncomeInconsistent: false,
        BureauScore: 700, BureauMinScore: 600, BureauReferScore: 650, BureauAdverseListing: false,
        AutoApprovalMaxAmount: 3000m, ConcurrentLoans: 0, MaxConcurrentLoans: 1);

    [Fact]
    public void A_clean_application_is_approved_automatically()
    {
        var result = DecisionEngine.Decide(Clean());

        Assert.Equal(DecisionOutcome.Approved, result.Outcome);
        Assert.Null(result.DominantReasonCode);
        Assert.All(result.Rules, r => Assert.Equal(RuleResult.Pass, r.Result));
    }

    [Fact]
    public void The_decision_is_deterministic()
    {
        var a = DecisionEngine.Decide(Clean() with { BureauScore = 640 });
        var b = DecisionEngine.Decide(Clean() with { BureauScore = 640 });

        Assert.Equal(a.Outcome, b.Outcome);
        Assert.Equal(a.Rules.Select(r => (r.Rule, r.Result, r.ReasonCode)), b.Rules.Select(r => (r.Rule, r.Result, r.ReasonCode)));
    }

    public static IEnumerable<object[]> HardStops() =>
    [
        [Clean() with { GateOpen = false, GateReason = "Emergency stop" }, DecisionOutcome.Declined, "LENDING_BLOCKED"],
        [Clean() with { IsNaturalPerson = false }, DecisionOutcome.Declined, "NOT_NATURAL_PERSON"],
        [Clean() with { AgeYears = 17 }, DecisionOutcome.Declined, "UNDER_AGE"],
        [Clean() with { CourtOrderDeclared = true }, DecisionOutcome.Referred, "COURT_ORDER_DECLARED"],
        [Clean() with { DebtReviewActive = true }, DecisionOutcome.Declined, "DEBT_REVIEW_ACTIVE"],
        [Clean() with { Identity = IdentityStatus.Failed }, DecisionOutcome.Declined, "IDENTITY_FAILED"],
        [Clean() with { Identity = IdentityStatus.NotVerified }, DecisionOutcome.Referred, "IDENTITY_NOT_VERIFIED"],
        [Clean() with { AssessmentExists = false }, DecisionOutcome.Referred, "NO_ASSESSMENT"],
        [Clean() with { Principal = 8000.01m }, DecisionOutcome.Declined, "PRINCIPAL_ABOVE_LIMIT"],
        [Clean() with { TermMonths = 7 }, DecisionOutcome.Declined, "TERM_ABOVE_LIMIT"],
        [Clean() with { Affordability = AffordabilityResult.Fail }, DecisionOutcome.Declined, "AFFORDABILITY_FAIL"],
        [Clean() with { OverIndebtedness = TestResult.Fail }, DecisionOutcome.Declined, "OVER_INDEBTED"]
    ];

    [Theory]
    [MemberData(nameof(HardStops))]
    public void Hard_stops_can_never_be_overridden(DecisionInput input, DecisionOutcome outcome, string code)
    {
        var result = DecisionEngine.Decide(input);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(code, result.DominantReasonCode);
        Assert.False(result.CanOfficerOverride);
    }

    public static IEnumerable<object[]> Referrals() =>
    [
        [Clean() with { Affordability = AffordabilityResult.Refer }, "AFFORDABILITY_REFER"],
        [Clean() with { OverIndebtedness = TestResult.InsufficientInformation }, "INSUFFICIENT_DEBT_INFORMATION"],
        [Clean() with { Understanding = UnderstandingState.Failed }, "UNDERSTANDING_FAILED"],
        [Clean() with { DataComplete = false, DataMessage = "Payslips are missing." }, "DATA_INCOMPLETE"],
        [Clean() with { IncomeInconsistent = true }, "INCOME_INCONSISTENT"],
        [Clean() with { BureauScore = null }, "NO_BUREAU_SCORE"],
        [Clean() with { BureauScore = 620 }, "SCORE_BORDERLINE"],
        [Clean() with { BureauAdverseListing = true }, "ADVERSE_LISTING"],
        [Clean() with { Principal = 3000.01m }, "ABOVE_AUTO_APPROVAL_LIMIT"],
        [Clean() with { AutoApprovalMaxAmount = null }, "ABOVE_AUTO_APPROVAL_LIMIT"],
        [Clean() with { ConcurrentLoans = 1 }, "TOO_MANY_LOANS"]
    ];

    [Theory]
    [MemberData(nameof(Referrals))]
    public void Missing_conflicting_or_borderline_data_is_referred_and_a_credit_officer_may_override(DecisionInput input, string code)
    {
        var result = DecisionEngine.Decide(input);

        Assert.Equal(DecisionOutcome.Referred, result.Outcome);
        Assert.Equal(code, result.DominantReasonCode);
        Assert.True(result.CanOfficerOverride);
    }

    [Fact]
    public void A_score_below_the_minimum_is_declined() =>
        Assert.Equal("SCORE_BELOW_MINIMUM", DecisionEngine.Decide(Clean() with { BureauScore = 599 }).DominantReasonCode);

    [Fact]
    public void Exactly_8000_and_exactly_six_months_pass_the_product_limits()
    {
        var result = DecisionEngine.Decide(Clean() with { Principal = 8000m, TermMonths = 6, AutoApprovalMaxAmount = 8000m });

        Assert.Equal(DecisionOutcome.Approved, result.Outcome);
    }

    [Fact]
    public void A_decline_outranks_a_referral_and_legal_stops_outrank_everything()
    {
        var result = DecisionEngine.Decide(Clean() with
        {
            AgeYears = 16, Affordability = AffordabilityResult.Refer, BureauScore = 500, DataComplete = false
        });

        Assert.Equal(DecisionOutcome.Declined, result.Outcome);
        Assert.Equal("UNDER_AGE", result.DominantReasonCode);
    }

    [Fact]
    public void The_stop_cannot_be_bypassed_by_a_good_score_or_high_income()
    {
        var result = DecisionEngine.Decide(Clean() with { DebtReviewActive = true, BureauScore = 850, AutoApprovalMaxAmount = 8000m });

        Assert.Equal(DecisionOutcome.Declined, result.Outcome);
    }

    [Fact]
    public void The_explain_view_lists_every_rule_in_stage_order()
    {
        var rules = DecisionEngine.Decide(Clean()).Rules;

        Assert.Equal(rules.OrderBy(r => r.Stage).Select(r => r.Rule), rules.Select(r => r.Rule));
        Assert.Contains(rules, r => r.Stage == 1);
        Assert.Contains(rules, r => r.Stage == 2);
        Assert.Contains(rules, r => r.Stage == 3);
    }
}

public class ChargeCatalogueTests
{
    [Theory]
    [InlineData("LateFee")]
    [InlineData("AdminFee")]
    [InlineData("")]
    public void Anything_outside_the_seven_permitted_charges_is_refused(string type)
    {
        var result = ChargeCatalogue.Check(new ChargeRequest(type, 10m));

        Assert.False(result.Allowed);
        Assert.Equal("UNKNOWN_CHARGE_TYPE", result.Code);
    }

    [Fact]
    public void The_seven_permitted_types_are_the_catalogue() =>
        Assert.Equal(7, ChargeCatalogue.Types.Count);

    [Fact]
    public void An_amount_above_its_cap_is_refused() =>
        Assert.Equal("ABOVE_CAP", ChargeCatalogue.Check(new ChargeRequest("ServiceFee", 61m, Cap: 60m)).Code);

    [Fact]
    public void A_charge_within_its_cap_is_allowed() =>
        Assert.True(ChargeCatalogue.Check(new ChargeRequest("ServiceFee", 60m, Cap: 60m)).Allowed);

    [Fact]
    public void A_default_charge_needs_an_open_default_and_a_required_letter()
    {
        Assert.Equal("TRIGGER_NOT_MET", ChargeCatalogue.Check(new ChargeRequest("DefaultAdminCharge", 50m)).Code);
        Assert.Equal("TRIGGER_NOT_MET", ChargeCatalogue.Check(new ChargeRequest("DefaultAdminCharge", 50m, DefaultEpisodeOpen: true)).Code);
        Assert.True(ChargeCatalogue.Check(new ChargeRequest(
            "DefaultAdminCharge", 50m, DefaultEpisodeOpen: true, RequiredLetterRecorded: true, PrincipalAtDefault: 1000m)).Allowed);
    }

    [Fact]
    public void Collection_costs_need_enforcement_eligibility() =>
        Assert.Equal("TRIGGER_NOT_MET", ChargeCatalogue.Check(new ChargeRequest("CollectionCost", 500m, DefaultEpisodeOpen: true)).Code);

    [Fact]
    public void Charges_during_a_default_cannot_pass_the_principal_at_default()
    {
        var within = new ChargeRequest("Interest", 100m, DefaultEpisodeOpen: true, AccruedDuringDefault: 800m, PrincipalAtDefault: 1000m);
        var beyond = within with { Amount = 200.01m };

        Assert.True(ChargeCatalogue.Check(within).Allowed);
        Assert.Equal("IN_DUPLUM_LIMIT", ChargeCatalogue.Check(beyond).Code);
    }
}

public class ClassificationTests
{
    private static readonly ClassificationRules Rules = new(15_000m, 250_000m, 8_000m, 6);

    [Theory]
    [InlineData(8000, 6, SizeCategory.Small, SubSector.ShortTermCredit, true)]
    [InlineData(8000.01, 6, SizeCategory.Small, SubSector.UnsecuredCredit, false)]
    [InlineData(8000, 7, SizeCategory.Small, SubSector.UnsecuredCredit, false)]
    [InlineData(15000, 6, SizeCategory.Small, SubSector.UnsecuredCredit, false)]
    [InlineData(15000.01, 6, SizeCategory.Intermediate, SubSector.UnsecuredCredit, false)]
    [InlineData(250000, 12, SizeCategory.Large, SubSector.UnsecuredCredit, false)]
    public void Size_and_sub_sector_follow_the_thresholds(
        double principal, int term, SizeCategory size, SubSector subSector, bool offered)
    {
        var result = AgreementClassifier.Classify((decimal)principal, term, Rules);

        Assert.Equal(size, result.Size);
        Assert.Equal(subSector, result.SubSector);
        Assert.Equal(offered, result.IsOffered);
    }
}

public class QuotationExpiryTests
{
    private static readonly BusinessDayCalendar Calendar = new();

    [Fact]
    public void A_quotation_presented_on_a_monday_expires_the_next_monday() =>
        Assert.Equal(new DateOnly(2025, 3, 10), Calendar.AddBusinessDays(new DateOnly(2025, 3, 3), 5));

    [Fact]
    public void A_quotation_presented_on_a_friday_expires_the_next_friday() =>
        Assert.Equal(new DateOnly(2025, 3, 14), Calendar.AddBusinessDays(new DateOnly(2025, 3, 7), 5));

    [Fact]
    public void A_public_holiday_extends_the_validity() =>
        // Presented Monday 17 March 2025; Human Rights Day (Fri 21 March) is skipped.
        Assert.Equal(new DateOnly(2025, 3, 25), Calendar.AddBusinessDays(new DateOnly(2025, 3, 17), 5));

    [Fact]
    public void The_easter_long_weekend_extends_the_validity() =>
        Assert.Equal(new DateOnly(2025, 4, 25), Calendar.AddBusinessDays(new DateOnly(2025, 4, 16), 5));
}

public class ClauseScreeningTests
{
    [Theory]
    [InlineData("The consumer waives all rights under the Act.", "S90-WAIVER")]
    [InlineData("The consumer grants a power of attorney to the lender.", "S90-POA")]
    [InlineData("Any money paid is forfeited on default.", "S90-FORFEIT")]
    [InlineData("The consumer must deposit their ID book with the lender.", "S90-ID-DOCUMENT")]
    [InlineData("The lender may set off any amount against deposits.", "S90-SETOFF")]
    [InlineData("The interest rate is a variable rate.", "S90-VARIABLE")]
    [InlineData("The consumer consents to the jurisdiction of any court.", "S90-JURISDICTION")]
    public void Unlawful_wording_is_flagged(string text, string ruleId) =>
        Assert.Contains(ProhibitedClauses.Scan(text), h => h.RuleId == ruleId);

    [Fact]
    public void Plain_clean_wording_passes() =>
        Assert.Empty(ProhibitedClauses.Scan("You will repay the loan in three monthly instalments of the amount shown."));

    [Fact]
    public void Empty_text_has_no_hits() => Assert.Empty(ProhibitedClauses.Scan(null));
}
