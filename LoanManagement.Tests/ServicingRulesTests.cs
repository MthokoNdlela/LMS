using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Tests;

public class StatementAndChangeRuleTests
{
    private static readonly BusinessDayCalendar Cal = new();

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(3, true, true)]
    [InlineData(3, false, false)]
    [InlineData(4, true, false)]
    [InlineData(0, true, false)]
    public void Statement_interval_is_limited_and_needs_a_recorded_agreement(int months, bool agreed, bool valid)
    {
        var error = StatementRules.ValidateInterval(months, agreed ? new DateOnly(2025, 1, 1) : null);
        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void A_quiet_period_needs_no_statement()
    {
        Assert.False(StatementRules.Required(0, 0));
        Assert.True(StatementRules.Required(1, 0));
        Assert.True(StatementRules.Required(0, 500));
    }

    [Fact]
    public void A_fixed_rate_cannot_be_raised_without_agreement()
    {
        var r = ChangeRules.Assess(ChangeSubject.InterestRate, 5m, 6m, false, false, 20);
        Assert.False(r.Allowed);
        Assert.NotNull(r.BlockedReason);
    }

    [Fact]
    public void A_variable_rate_rise_is_allowed_with_notice()
    {
        var r = ChangeRules.Assess(ChangeSubject.InterestRate, 5m, 6m, false, true, 20);
        Assert.True(r.Allowed);
        Assert.Equal(20, r.NoticeBusinessDays);
        Assert.Equal(ChangeKind.Unilateral, r.Kind);
    }

    [Fact]
    public void Favourable_and_agreed_changes_need_no_notice()
    {
        Assert.Equal(ChangeKind.ConsumerFavourable, ChangeRules.Assess(ChangeSubject.InterestRate, 6m, 5m, false, false, 20).Kind);
        var agreed = ChangeRules.Assess(ChangeSubject.ShortenTerm, 12m, 6m, true, false, 20);
        Assert.True(agreed.Allowed);
        Assert.True(agreed.NeedsSignature);
    }

    [Theory]
    [InlineData(ChangeSubject.FeeMethod)]
    [InlineData(ChangeSubject.ShortenTerm)]
    [InlineData(ChangeSubject.Other)]
    public void Other_unilateral_changes_are_blocked(ChangeSubject subject) =>
        Assert.False(ChangeRules.Assess(subject, 1m, 2m, false, true, 20).Allowed);

    [Fact]
    public void Notice_period_counts_business_days_from_delivery()
    {
        var delivered = new DateOnly(2025, 3, 3);
        var effective = ChangeRules.EarliestEffective(delivered, 20, Cal);
        Assert.Equal(20, Cal.CountBusinessDays(delivered, effective));
    }
}

public class EnforcementAndStateTests
{
    private static readonly BusinessDayCalendar Cal = new();

    private static EligibilityInput Ready(DateOnly today) => new(
        today, today.AddDays(-60), Section129Delivery.RegisteredMail, true, Section129Delivery.RegisteredMail,
        today.AddDays(-30), true, NoticeResponse.None, false, false, false, false, false, false);

    [Fact]
    public void A_fully_documented_default_is_eligible()
    {
        var r = EnforcementEligibility.Evaluate(Ready(new DateOnly(2025, 6, 2)), Cal);
        Assert.True(r.Eligible, string.Join("; ", r.Reasons));
    }

    [Fact]
    public void Too_few_days_after_delivery_blocks_enforcement()
    {
        var today = new DateOnly(2025, 6, 2);
        var r = EnforcementEligibility.Evaluate(Ready(today) with { NoticeDeliveredOn = today.AddDays(-3) }, Cal);
        Assert.False(r.Eligible);
    }

    [Fact]
    public void Missing_proof_blocks_enforcement() =>
        Assert.False(EnforcementEligibility.Evaluate(Ready(new DateOnly(2025, 6, 2)) with { ProofComplete = false }, Cal).Eligible);

    [Fact]
    public void A_notice_sent_the_wrong_way_blocks_enforcement() =>
        Assert.False(EnforcementEligibility.Evaluate(Ready(new DateOnly(2025, 6, 2)) with { NoticeMethod = Section129Delivery.PersonalDelivery }, Cal).Eligible);

    [Fact]
    public void An_unstated_delivery_preference_blocks_enforcement() =>
        Assert.False(EnforcementEligibility.Evaluate(Ready(new DateOnly(2025, 6, 2)) with { Preference = Section129Delivery.NotSet }, Cal).Eligible);

    [Fact]
    public void Disputes_debt_review_and_prescription_each_block_enforcement()
    {
        var baseline = Ready(new DateOnly(2025, 6, 2));
        Assert.False(EnforcementEligibility.Evaluate(baseline with { OpenDispute = true }, Cal).Eligible);
        Assert.False(EnforcementEligibility.Evaluate(baseline with { DebtReviewActive = true }, Cal).Eligible);
        Assert.False(EnforcementEligibility.Evaluate(baseline with { AdrOrTribunalPending = true }, Cal).Eligible);
        Assert.False(EnforcementEligibility.Evaluate(baseline with { Prescribed = true }, Cal).Eligible);
        Assert.False(EnforcementEligibility.Evaluate(baseline with { Response = NoticeResponse.AcceptedPlan, PlanKept = true }, Cal).Eligible);
    }

    [Fact]
    public void Reinstatement_adds_overdue_charges_and_costs() =>
        Assert.Equal(1250.50m, EnforcementEligibility.Reinstatement(1000m, 200.25m, 50.25m));

    [Theory]
    [InlineData(0, "Current")]
    [InlineData(1, "1-30")]
    [InlineData(30, "1-30")]
    [InlineData(31, "31-60")]
    [InlineData(95, "91-120")]
    [InlineData(400, "120+")]
    public void Aging_buckets(int days, string bucket) => Assert.Equal(bucket, DefaultAging.Bucket(days));

    private static TransitionContext Ctx(
        bool eligible = false, bool hold = false, bool court = false, bool notice = false, bool cleared = false,
        bool zero = false, bool approved = false) => new(eligible, hold, court, notice, cleared, zero, approved, false);

    [Fact]
    public void Enforcement_needs_an_eligible_result()
    {
        Assert.False(LoanStateMachine.Check(LoanStatus.DefaultNoticeSent, LoanStatus.InEnforcement, Ctx()).Allowed);
        Assert.True(LoanStateMachine.Check(LoanStatus.DefaultNoticeSent, LoanStatus.InEnforcement, Ctx(eligible: true)).Allowed);
    }

    [Fact]
    public void A_loan_cannot_skip_the_notice_step() =>
        Assert.False(LoanStateMachine.Check(LoanStatus.Active, LoanStatus.InEnforcement, Ctx(eligible: true)).Allowed);

    [Fact]
    public void A_default_notice_state_needs_a_notice() =>
        Assert.False(LoanStateMachine.Check(LoanStatus.InArrears, LoanStatus.DefaultNoticeSent, Ctx()).Allowed);

    [Fact]
    public void Debt_review_can_be_entered_from_open_states_and_blocks_enforcement()
    {
        Assert.True(LoanStateMachine.Check(LoanStatus.InArrears, LoanStatus.UnderDebtReview, Ctx()).Allowed);
        Assert.False(LoanStateMachine.Check(LoanStatus.UnderDebtReview, LoanStatus.InEnforcement, Ctx(eligible: true)).Allowed);
    }

    [Fact]
    public void Returning_to_active_needs_cleared_arrears()
    {
        Assert.False(LoanStateMachine.Check(LoanStatus.InArrears, LoanStatus.Active, Ctx()).Allowed);
        Assert.True(LoanStateMachine.Check(LoanStatus.InArrears, LoanStatus.Active, Ctx(cleared: true)).Allowed);
    }

    [Fact]
    public void Write_off_and_termination_need_compliance_approval()
    {
        Assert.False(LoanStateMachine.Check(LoanStatus.InEnforcement, LoanStatus.WrittenOff, Ctx()).Allowed);
        Assert.True(LoanStateMachine.Check(LoanStatus.InEnforcement, LoanStatus.WrittenOff, Ctx(approved: true)).Allowed);
    }

    [Fact]
    public void Closing_needs_a_zero_balance()
    {
        Assert.False(LoanStateMachine.Check(LoanStatus.Settled, LoanStatus.Closed, Ctx()).Allowed);
        Assert.True(LoanStateMachine.Check(LoanStatus.Settled, LoanStatus.Closed, Ctx(zero: true)).Allowed);
    }
}

public class PrescriptionAndSafeguardTests
{
    [Fact]
    public void Prescription_restarts_at_the_latest_interruption()
    {
        var due = new DateOnly(2020, 1, 1);
        Assert.Equal(new DateOnly(2023, 1, 1), Prescription.Date(due, [], 3));
        Assert.Equal(new DateOnly(2024, 6, 1), Prescription.Date(due, [new DateOnly(2021, 6, 1)], 3));
        Assert.Equal(new DateOnly(2025, 2, 1), Prescription.Date(due, [new DateOnly(2021, 6, 1), new DateOnly(2022, 2, 1)], 3));
    }

    [Fact]
    public void Prescription_status()
    {
        var date = new DateOnly(2025, 1, 1);
        Assert.Equal("Prescribed", Prescription.Status(date, new DateOnly(2025, 1, 1)));
        Assert.Equal("Approaching", Prescription.Status(date, new DateOnly(2024, 10, 1)));
        Assert.Equal("Running", Prescription.Status(date, new DateOnly(2023, 1, 1)));
    }

    [Theory]
    [InlineData("Customer gave card 4111 1111 1111 1111 over the phone", true)]
    [InlineData("Customer says his PIN is 4821", true)]
    [InlineData("We are holding her ID book until she pays", true)]
    [InlineData("Customer promised to pay on Friday, reference 1234567890123", false)]
    [InlineData("Left voicemail, will call back Tuesday", false)]
    public void Collection_notes_are_scanned_for_secrets(string note, bool flagged) =>
        Assert.Equal(flagged, CollectionSafeguards.Scan(note) is not null);

    private static PaymentAuthorisation Auth() => new()
    {
        LoanId = 1, MaxAmount = 600m, FormulaIsAmountDue = true, PermittedDays = "25,26", AccountToken = "tok",
        Form27SentAt = DateTime.UtcNow, ReducedToWritingOn = new DateOnly(2025, 1, 1)
    };

    [Fact]
    public void A_debit_inside_the_authorisation_is_allowed() =>
        Assert.True(DebitOrderRules.Check(Auth(), 1, 500m, new DateOnly(2025, 2, 25), "tok", 500m, false, null).Allowed);

    [Fact]
    public void A_debit_outside_the_authorisation_is_refused()
    {
        var a = Auth();
        var day = new DateOnly(2025, 2, 25);
        Assert.False(DebitOrderRules.Check(a, 1, 550m, day, "tok", 500m, false, null).Allowed);
        Assert.False(DebitOrderRules.Check(a, 1, 700m, day, "tok", 900m, false, null).Allowed);
        Assert.False(DebitOrderRules.Check(a, 1, 500m, new DateOnly(2025, 2, 10), "tok", 500m, false, null).Allowed);
        Assert.False(DebitOrderRules.Check(a, 1, 500m, day, "other", 500m, false, null).Allowed);
        Assert.False(DebitOrderRules.Check(a, 1, 500m, day, "tok", 500m, true, "Disputed").Allowed);
        Assert.False(DebitOrderRules.Check(a, 2, 500m, day, "tok", 500m, false, null).Allowed);
        a.Form27SentAt = null;
        Assert.False(DebitOrderRules.Check(a, 1, 500m, day, "tok", 500m, false, null).Allowed);
    }

    [Fact]
    public void A_cancelled_authorisation_cannot_be_used()
    {
        var a = Auth();
        a.Status = AuthorisationStatus.CancelledByConsumer;
        Assert.False(DebitOrderRules.Check(a, 1, 500m, new DateOnly(2025, 2, 25), "tok", 500m, false, null).Allowed);
    }

    [Fact]
    public void Retention_runs_from_the_earliest_date_with_a_legal_floor()
    {
        var end = RetentionRules.EndsOn([new DateOnly(2025, 3, 1), new DateOnly(2025, 1, 1), null], 3, 5);
        Assert.Equal(new DateOnly(2030, 1, 1), end);
    }

    [Fact]
    public void A_void_agreement_refund_includes_interest()
    {
        var refund = LegalOrderRules.Refund([(new DateOnly(2025, 1, 1), 1000m)], 5m, new DateOnly(2026, 1, 1));
        Assert.Equal(1000m + 1000m * 0.05m * 12m, refund);
    }
}
