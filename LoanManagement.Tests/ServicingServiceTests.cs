using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class FakeSequences : ISequences
{
    private int _n;
    public Task<string> NextAsync(string sequence, string prefix, CancellationToken ct) => Task.FromResult($"{prefix}-{++_n:D6}");
}

// A signed loan plus every servicing service wired to one in-memory database.
public class ServicingHarness
{
    public OriginationHarness H { get; private set; } = null!;
    public AppDbContext Db => H.Db;
    public Loan Loan { get; private set; } = null!;
    public RegulatoryParameters Parameters { get; private set; } = null!;
    public BusinessDays Days { get; private set; } = null!;
    public LedgerService Ledger { get; private set; } = null!;
    public PaymentService Payments { get; private set; } = null!;
    public RightsService Rights { get; private set; } = null!;
    public StatementService Statements { get; private set; } = null!;
    public DisputeService Disputes { get; private set; } = null!;
    public DebitOrderService Debit { get; private set; } = null!;
    public ChangeService Changes { get; private set; } = null!;
    public CollectionsService Collections { get; private set; } = null!;
    public ComplianceMonitor Monitor { get; private set; } = null!;
    public TestUser User { get; } = new(7, "officer");

    public static async Task<ServicingHarness> CreateAsync(int monthsAgo = 0)
    {
        var s = new ServicingHarness { H = new OriginationHarness() };
        var agreement = await s.H.ApprovedToAgreementAsync(InsuranceCover.None);
        var signed = await s.H.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);
        Assert.True(signed.Ok, signed.Error);

        s.Loan = await s.Db.Loans.Include(l => l.Schedule).SingleAsync();
        if (monthsAgo > 0)
        {
            s.Loan.DisbursementDate = s.Loan.DisbursementDate.AddMonths(-monthsAgo);
            foreach (var r in s.Loan.Schedule) r.DueDate = r.DueDate.AddMonths(-monthsAgo);
            s.Loan.ScheduleBaseJson = ScheduleSnapshot.Write(s.Loan.Schedule);
            await s.Db.SaveChangesAsync();
        }

        var seq = new FakeSequences();
        s.Parameters = new RegulatoryParameters(s.Db);
        s.Days = new BusinessDays(s.Db);
        s.Ledger = new LedgerService(s.Db, s.User);
        s.Payments = new PaymentService(s.Db, s.User, s.Parameters, s.Ledger);
        s.Rights = new RightsService(s.Db, s.Parameters, s.User);
        s.Statements = new StatementService(s.Db, s.Ledger, seq, s.H.Delivery, s.Days, s.Parameters, s.User);
        s.Disputes = new DisputeService(s.Db, seq, s.Days, s.Parameters, s.Rights, s.User);
        s.Debit = new DebitOrderService(s.Db, s.H.Delivery, s.User);
        s.Changes = new ChangeService(s.Db, s.Days, s.Parameters, s.Rights, s.H.Delivery, s.Ledger, s.User);
        s.Collections = new CollectionsService(s.Db, s.User, new FakeAccess(), s.Days, s.Parameters, s.H.Delivery, s.Rights, s.Ledger);
        s.Monitor = new ComplianceMonitor(s.Db, s.User, s.Days, s.Statements, s.Collections);
        return s;
    }
}

public class StatementAndQuoteServiceTests
{
    [Fact]
    public async Task Statements_chain_the_closing_balance_into_the_next_opening_balance()
    {
        var s = await ServicingHarness.CreateAsync(2);
        var start = s.Loan.DisbursementDate;

        var first = await s.Statements.GenerateAsync(s.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default);
        var second = await s.Statements.GenerateAsync(s.Loan.Id, start.AddMonths(1), start.AddMonths(2).AddDays(-1), false, default);

        Assert.True(first.Ok, first.Error);
        Assert.True(second.Ok, second.Error);
        Assert.Equal(first.Value!.ClosingCents, second.Value!.OpeningCents);
        Assert.Contains("FORM 26", first.Value.Text);
        Assert.NotNull(first.Value.DeliveryProof);
    }

    [Fact]
    public async Task A_statement_is_refused_when_the_account_moved_after_the_previous_statement()
    {
        var s = await ServicingHarness.CreateAsync(2);
        var start = s.Loan.DisbursementDate;
        await s.Statements.GenerateAsync(s.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default);

        var paid = await s.Payments.RecordAsync(s.Loan.Id, 100m, start.AddDays(5), PaymentMethod.Eft, "late", default);
        Assert.True(paid.Ok, paid.Error);

        var next = await s.Statements.GenerateAsync(s.Loan.Id, start.AddMonths(1), start.AddMonths(2).AddDays(-1), false, default);
        Assert.False(next.Ok);
        Assert.Contains("does not match", next.Error);
    }

    [Fact]
    public async Task A_duplicate_statement_is_marked_and_does_not_break_the_chain()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var start = s.Loan.DisbursementDate;
        var first = await s.Statements.GenerateAsync(s.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default);

        var copy = await s.Statements.DuplicateAsync(first.Value!.Id, default);

        Assert.True(copy.Ok, copy.Error);
        Assert.True(copy.Value!.IsDuplicate);
        Assert.Contains("DUPLICATE", copy.Value.Text);
    }

    [Fact]
    public async Task A_statement_interval_over_three_months_needs_the_written_agreement()
    {
        var s = await ServicingHarness.CreateAsync();
        Assert.False((await s.Statements.SetIntervalAsync(s.Loan.Id, 3, null, default)).Ok);
        Assert.False((await s.Statements.SetIntervalAsync(s.Loan.Id, 4, TestDb.Today, default)).Ok);
        Assert.True((await s.Statements.SetIntervalAsync(s.Loan.Id, 3, TestDb.Today, default)).Ok);
    }

    [Fact]
    public async Task A_balance_request_by_phone_needs_a_note_and_is_due_in_business_days()
    {
        var s = await ServicingHarness.CreateAsync(1);
        Assert.False((await s.Statements.RequestBalanceAsync(s.Loan.Id, RequestChannel.Phone, null, null, true, null, false, null, default)).Ok);

        var ok = await s.Statements.RequestBalanceAsync(s.Loan.Id, RequestChannel.Phone, null, null, true, "Called 10:15, asked for balance", false, null, default);
        Assert.True(ok.Ok, ok.Error);
        Assert.Equal(10, (await s.Days.CalendarAsync(default)).CountBusinessDays(TestDb.Today, ok.Value!.DueOn));

        var delivered = await s.Statements.DeliverBalanceAsync(ok.Value.Id, default);
        Assert.Equal(BalanceRequestStatus.Delivered, delivered.Value!.Status);
    }

    [Fact]
    public async Task A_repeat_balance_request_inside_three_months_is_not_required_unless_overridden()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var first = await s.Statements.RequestBalanceAsync(s.Loan.Id, RequestChannel.Email, null, null, false, null, false, null, default);
        await s.Statements.DeliverBalanceAsync(first.Value!.Id, default);

        var again = await s.Statements.RequestBalanceAsync(s.Loan.Id, RequestChannel.Email, null, null, false, null, false, null, default);
        var forced = await s.Statements.RequestBalanceAsync(s.Loan.Id, RequestChannel.Email, null, null, false, null, true, null, default);

        Assert.Equal(BalanceRequestStatus.NotRequired, again.Value!.Status);
        Assert.Equal(BalanceRequestStatus.Open, forced.Value!.Status);
    }

    [Fact]
    public async Task Paying_a_delivered_settlement_quote_settles_the_loan()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var quote = await s.Statements.QuoteSettlementAsync(s.Loan.Id, default);
        Assert.True(quote.Ok, quote.Error);
        Assert.False((await s.Statements.PayQuoteAsync(quote.Value!.Id, s.Payments, default)).Ok);

        var delivered = await s.Statements.DeliverQuoteAsync(quote.Value.Id, default);
        Assert.NotNull(delivered.Value!.ValidUntil);

        var paid = await s.Statements.PayQuoteAsync(quote.Value.Id, s.Payments, default);
        Assert.True(paid.Ok, paid.Error);
        Assert.Equal(QuoteStatus.Honoured, paid.Value!.Status);
        Assert.Equal(LoanStatus.Settled, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.True((await s.Statements.PaidUpLetterAsync(s.Loan.Id, default)).Ok);
    }

    [Fact]
    public async Task An_expired_settlement_quote_cannot_be_paid()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var quote = await s.Statements.QuoteSettlementAsync(s.Loan.Id, default);
        await s.Statements.DeliverQuoteAsync(quote.Value!.Id, default);
        quote.Value.ValidUntil = TestDb.Today.AddDays(-1);
        await s.Db.SaveChangesAsync();

        var paid = await s.Statements.PayQuoteAsync(quote.Value.Id, s.Payments, default);

        Assert.False(paid.Ok);
        Assert.Equal(QuoteStatus.Expired, (await s.Db.SettlementQuotes.AsNoTracking().SingleAsync()).Status);
    }
}

public class DisputeRightsAndChangeServiceTests
{
    [Fact]
    public async Task A_dispute_sets_a_deadline_flags_the_consumer_and_must_be_answered_before_closing()
    {
        var s = await ServicingHarness.CreateAsync(1);

        var opened = await s.Disputes.OpenAsync(s.Loan.Id, RequestChannel.Email, "Fee is wrong", [1], 60m, null, default);

        Assert.True(opened.Ok, opened.Error);
        Assert.True(opened.Value!.ResponseDue > TestDb.Today);
        Assert.True(await s.Disputes.HasOpenAsync(s.Loan.Id, default));
        Assert.Equal(1, await s.Db.RightsFlags.CountAsync());
        Assert.False((await s.Disputes.CloseAsync(opened.Value.Id, default)).Ok);

        await s.Disputes.AnswerAsync(opened.Value.Id, false, "The fee was charged as agreed.", null, default);
        Assert.True((await s.Disputes.CloseAsync(opened.Value.Id, default)).Ok);
        Assert.False(await s.Disputes.HasOpenAsync(s.Loan.Id, default));
    }

    [Fact]
    public async Task A_referred_dispute_stays_open_until_the_outcome_is_recorded()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var d = (await s.Disputes.OpenAsync(s.Loan.Id, RequestChannel.Email, "Wrong", null, 10m, null, default)).Value!;
        await s.Disputes.AnswerAsync(d.Id, false, "Disagree", null, default);

        Assert.False((await s.Disputes.EscalateAsync(d.Id, DisputeStatus.Tribunal, "", default)).Ok);
        Assert.True((await s.Disputes.EscalateAsync(d.Id, DisputeStatus.Tribunal, "NCT/123", default)).Ok);
        Assert.False((await s.Disputes.CloseAsync(d.Id, default)).Ok);
        Assert.True(await s.Disputes.HasOpenAsync(s.Loan.Id, default));
    }

    [Fact]
    public async Task After_a_right_is_exercised_an_adverse_step_needs_a_second_persons_approval()
    {
        var s = await ServicingHarness.CreateAsync(1);
        await s.Disputes.OpenAsync(s.Loan.Id, RequestChannel.Email, "Wrong", null, 10m, null, default);
        Assert.False(await s.Rights.ApprovedAsync(s.Loan.Id, AdverseActionType.LegalHandover, default));

        var request = (await s.Rights.RequestAsync(s.Loan.Id, AdverseActionType.LegalHandover, "Hand over", null, default)).Value!;
        var same = await s.Rights.DecideAsync(request.Id, true, "I agree", default);
        Assert.Equal(403, same.Status);

        var other = new RightsService(s.Db, s.Parameters, new TestUser(8, "second"));
        Assert.False((await other.DecideAsync(request.Id, true, "", default)).Ok);
        Assert.True((await other.DecideAsync(request.Id, true, "Reviewed the file", default)).Ok);
        Assert.True(await s.Rights.ApprovedAsync(s.Loan.Id, AdverseActionType.LegalHandover, default));
    }

    [Fact]
    public async Task A_fixed_rate_cannot_be_increased_and_the_attempt_is_recorded()
    {
        var s = await ServicingHarness.CreateAsync(1);

        var r = await s.Changes.RequestAsync(s.Loan.Id, ChangeSubject.InterestRate, "Raise the rate", null, s.Loan.MonthlyInterestRatePercent + 1m, false, false, default);

        Assert.False(r.Ok);
        Assert.Equal(ChangeStatus.Blocked, r.Value!.Status);
        Assert.Equal(1, await s.Db.ChangeRequests.CountAsync());
    }

    [Fact]
    public async Task A_variable_rate_change_waits_for_the_notice_period_then_writes_a_new_term_version()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var newRate = s.Loan.MonthlyInterestRatePercent + 1m;
        var change = (await s.Changes.RequestAsync(s.Loan.Id, ChangeSubject.InterestRate, "Prime moved", null, newRate, false, true, default)).Value!;
        Assert.Equal(ChangeStatus.NoticeScheduled, change.Status);
        Assert.False((await s.Changes.ApplyAsync(change.Id, default)).Ok);

        var noticed = await s.Changes.DeliverNoticeAsync(change.Id, default);
        Assert.True(noticed.Ok, noticed.Error);
        Assert.True(noticed.Value!.EarliestEffective > TestDb.Today);
        Assert.False((await s.Changes.ApplyAsync(change.Id, default)).Ok);

        noticed.Value.EarliestEffective = TestDb.Today.AddDays(-1);
        await s.Db.SaveChangesAsync();
        var applied = await s.Changes.ApplyAsync(change.Id, default);

        Assert.True(applied.Ok, applied.Error);
        Assert.Equal(newRate, (await s.Db.Loans.AsNoTracking().SingleAsync()).MonthlyInterestRatePercent);
        Assert.Equal(new[] { 1, 2 }, await s.Db.LoanTermVersions.OrderBy(v => v.Version).Select(v => v.Version).ToArrayAsync());
    }

    [Fact]
    public async Task A_change_the_consumer_agreed_to_is_applied_after_it_is_signed()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var change = (await s.Changes.RequestAsync(s.Loan.Id, ChangeSubject.InterestRate, "Agreed increase", null, s.Loan.MonthlyInterestRatePercent + 1m, true, false, default)).Value!;
        Assert.Equal(ChangeStatus.AwaitingSignature, change.Status);
        Assert.False((await s.Changes.ApplyAsync(change.Id, default)).Ok);

        await s.Changes.SignAsync(change.Id, default);
        var applied = await s.Changes.ApplyAsync(change.Id, default);

        Assert.True(applied.Ok, applied.Error);
        Assert.NotNull(applied.Value!.AmendedAgreementDueBy);
    }
}

public class DebitOrderServiceTests
{
    private static async Task<(ServicingHarness S, PaymentAuthorisation Auth)> WithAuthorisation()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var auth = (await s.Debit.CreateAsync(s.Loan.Id, "Test Bank", "T Nkosi", "1234567890", 10_000m, true, "", "Signed mandate on 1 June", default)).Value!;
        return (s, auth);
    }

    [Fact]
    public async Task The_account_number_is_masked_and_never_stored()
    {
        var (s, auth) = await WithAuthorisation();

        Assert.Equal("****7890", auth.AccountMasked);
        Assert.DoesNotContain("1234567890", auth.AccountToken);
        Assert.False((await s.Debit.CreateAsync(s.Loan.Id, "B", "H", "123", 100m, true, "", "x", default)).Ok);
    }

    [Fact]
    public async Task A_debit_is_blocked_until_form_27_is_sent_and_the_authority_is_in_writing()
    {
        var (s, auth) = await WithAuthorisation();
        var before = await s.Debit.BuildFileAsync(TestDb.Today, default);
        Assert.Single(before);
        Assert.False(before[0].Allowed);

        s.Db.CollectionItems.RemoveRange(s.Db.CollectionItems);
        await s.Db.SaveChangesAsync();
        await s.Debit.ReduceToWritingAsync(auth.Id, TestDb.Today, default);
        Assert.True((await s.Debit.SendForm27Async(auth.Id, default)).Ok);

        var after = await s.Debit.BuildFileAsync(TestDb.Today, default);
        Assert.True(after[0].Allowed, after[0].Reason);
    }

    [Fact]
    public async Task A_debit_is_held_while_a_dispute_is_open()
    {
        var (s, auth) = await WithAuthorisation();
        await s.Debit.ReduceToWritingAsync(auth.Id, TestDb.Today, default);
        await s.Debit.SendForm27Async(auth.Id, default);
        await s.Disputes.OpenAsync(s.Loan.Id, RequestChannel.Email, "Wrong fee", null, 10m, null, default);

        var file = await s.Debit.BuildFileAsync(TestDb.Today, default);

        Assert.False(file[0].Allowed);
        Assert.Contains("dispute", file[0].Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_cancelled_authorisation_is_not_collected()
    {
        var (s, auth) = await WithAuthorisation();
        await s.Debit.CancelAsync(auth.Id, true, "Changed bank", default);

        Assert.Empty(await s.Debit.BuildFileAsync(TestDb.Today, default));
    }
}

public class CollectionsServiceTests
{
    [Fact]
    public async Task Default_detection_opens_an_episode_and_moves_the_loan_to_arrears()
    {
        var s = await ServicingHarness.CreateAsync(3);

        var (opened, _, _) = await s.Collections.DetectDefaultsAsync(TestDb.Today, default);

        Assert.Equal(1, opened);
        var episode = await s.Db.DefaultEpisodes.SingleAsync();
        Assert.True(episode.ArrearsAmount > 0m);
        Assert.NotEqual("Current", episode.Bucket);
        Assert.Equal(LoanStatus.InArrears, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.NotNull((await s.Db.Loans.AsNoTracking().SingleAsync()).FirstDefaultDate);
    }

    [Fact]
    public async Task Paying_the_arrears_closes_the_episode_and_returns_the_loan_to_active()
    {
        var s = await ServicingHarness.CreateAsync(2);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);
        Assert.Equal(LoanStatus.InArrears, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);

        var arrears = StatementService.Arrears(s.Loan, TestDb.Today);
        var paid = await s.Payments.RecordAsync(s.Loan.Id, arrears, TestDb.Today, PaymentMethod.Eft, "catch up", default);
        Assert.True(paid.Ok, paid.Error);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);

        Assert.Equal(LoanStatus.Active, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.NotNull((await s.Db.DefaultEpisodes.SingleAsync()).ClosedOn);
    }

    private static async Task<ServicingHarness> InDefaultWithNotice()
    {
        var s = await ServicingHarness.CreateAsync(3);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);
        return s;
    }

    [Fact]
    public async Task A_default_notice_needs_the_consumers_delivery_choice()
    {
        var s = await InDefaultWithNotice();
        Assert.False((await s.Collections.CreateNoticeAsync(s.Loan.Id, default)).Ok);

        await s.Collections.SetNoticePreferenceAsync(s.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        var notice = await s.Collections.CreateNoticeAsync(s.Loan.Id, default);

        Assert.True(notice.Ok, notice.Error);
        Assert.Equal(LoanStatus.DefaultNoticeSent, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Delivery_proof_must_match_the_chosen_method()
    {
        var s = await InDefaultWithNotice();
        await s.Collections.SetNoticePreferenceAsync(s.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        var notice = (await s.Collections.CreateNoticeAsync(s.Loan.Id, default)).Value!;

        Assert.False((await s.Collections.RecordDeliveryAsync(notice.Id, "RR123", null, null, null, TestDb.Today, default)).Ok);
        Assert.False((await s.Collections.RecordDeliveryAsync(notice.Id, null, "PO letter", null, null, TestDb.Today, default)).Ok);
        Assert.True((await s.Collections.RecordDeliveryAsync(notice.Id, "RR123", "Post office confirmation 55", null, null, TestDb.Today.AddDays(-20), default)).Ok);
    }

    [Fact]
    public async Task Enforcement_is_refused_without_a_valid_notice_and_allowed_with_one()
    {
        var s = await InDefaultWithNotice();
        await s.Collections.SetNoticePreferenceAsync(s.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);

        var early = await s.Collections.StartEnforcementAsync(s.Loan.Id, EnforcementKind.LegalHandover, null, default);
        Assert.False(early.Ok);
        Assert.Empty(s.Db.EnforcementRecords);

        var notice = (await s.Collections.CreateNoticeAsync(s.Loan.Id, default)).Value!;
        Assert.False((await s.Collections.StartEnforcementAsync(s.Loan.Id, EnforcementKind.LegalHandover, null, default)).Ok);

        await s.Collections.RecordDeliveryAsync(notice.Id, "RR123", "Post office confirmation 55", null, null, TestDb.Today.AddDays(-30), default);
        var started = await s.Collections.StartEnforcementAsync(s.Loan.Id, EnforcementKind.LegalHandover, "Hand to attorneys", default);

        Assert.True(started.Ok, started.Error);
        Assert.Equal(LoanStatus.InEnforcement, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.Single(s.Db.EnforcementRecords);
        Assert.Contains(await s.Db.LoanStateChanges.Select(c => c.To).ToListAsync(), t => t == LoanStatus.InEnforcement);
    }

    [Fact]
    public async Task An_open_dispute_blocks_enforcement_even_with_a_valid_notice()
    {
        var s = await InDefaultWithNotice();
        await s.Collections.SetNoticePreferenceAsync(s.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        var notice = (await s.Collections.CreateNoticeAsync(s.Loan.Id, default)).Value!;
        await s.Collections.RecordDeliveryAsync(notice.Id, "RR123", "Post office confirmation 55", null, null, TestDb.Today.AddDays(-30), default);
        await s.Disputes.OpenAsync(s.Loan.Id, RequestChannel.Email, "I do not owe this", null, 10m, null, default);

        var result = await s.Collections.CheckEligibilityAsync(s.Loan.Id, default);

        Assert.False(result.Value!.Eligible);
        Assert.Contains(result.Value.Reasons, r => r.Contains("disputed"));
    }

    [Fact]
    public async Task Debt_review_holds_the_loan_and_a_termination_notice_waits_for_the_decision_date()
    {
        var s = await InDefaultWithNotice();

        var review = await s.Collections.OpenDebtReviewAsync(s.Loan.CustomerId, TestDb.Today, "Counsellor A", null, [], default);

        Assert.True(review.Ok, review.Error);
        Assert.Equal(LoanStatus.UnderDebtReview, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.Contains(s.Db.StaffTasks, t => t.Kind == TaskKind.DebtReviewTerminationDecision);
        Assert.False((await s.Collections.GiveTerminationNoticeAsync(review.Value!.Id, TestDb.Today, default)).Ok);
        Assert.True((await s.Collections.GiveTerminationNoticeAsync(review.Value.Id, review.Value.TerminationDecisionDue, default)).Ok);

        var ended = await s.Collections.RecordOutcomeAsync(review.Value.Id, DebtReviewOutcome.CourtOrder, TestDb.Today, null, default);
        Assert.True(ended.Ok, ended.Error);
        Assert.Equal(LoanStatus.Restructured, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task A_court_order_needs_a_second_person_before_it_changes_the_account()
    {
        var s = await InDefaultWithNotice();
        var order = (await s.Collections.RecordOrderAsync(new LegalOrder
        {
            LoanId = s.Loan.Id, Type = LegalOrderType.SuspendedUntil, OrderDate = TestDb.Today, EffectiveFrom = TestDb.Today,
            EffectiveTo = TestDb.Today.AddDays(30), CopyReference = "Order file 12"
        }, default)).Value!;

        Assert.Equal(403, (await s.Collections.DecideOrderAsync(order.Id, true, default)).Status);

        var second = new CollectionsService(s.Db, new TestUser(8, "second"), new FakeAccess(), s.Days, s.Parameters, s.H.Delivery, s.Rights, s.Ledger);
        var approved = await second.DecideOrderAsync(order.Id, true, default);

        Assert.True(approved.Ok, approved.Error);
        Assert.Equal(LoanStatus.SuspendedByCourt, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task A_void_agreement_order_creates_a_refund_task_with_interest()
    {
        var s = await ServicingHarness.CreateAsync(1);
        await s.Payments.RecordAsync(s.Loan.Id, 100m, TestDb.Today, PaymentMethod.Eft, "p", default);
        var order = (await s.Collections.RecordOrderAsync(new LegalOrder
        {
            LoanId = s.Loan.Id, Type = LegalOrderType.DeclaredUnlawfulVoid, OrderDate = TestDb.Today, EffectiveFrom = TestDb.Today, CopyReference = "Order 9"
        }, default)).Value!;
        var second = new CollectionsService(s.Db, new TestUser(8, "second"), new FakeAccess(), s.Days, s.Parameters, s.H.Delivery, s.Rights, s.Ledger);

        var result = await second.DecideOrderAsync(order.Id, true, default);

        Assert.True(result.Ok, result.Error);
        var task = await s.Db.StaffTasks.SingleAsync(t => t.Kind == TaskKind.Refund);
        Assert.True(task.Amount >= 100m);
        Assert.Equal(LoanStatus.Terminated, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task A_loan_cannot_be_moved_to_a_state_the_machine_does_not_allow()
    {
        var s = await ServicingHarness.CreateAsync(1);

        var result = await s.Collections.TransitionAsync(s.Loan.Id, LoanStatus.InEnforcement, "Try it", null, false, false, default);

        Assert.False(result.Ok);
        Assert.Equal(LoanStatus.Active, (await s.Db.Loans.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Prescription_runs_from_default_and_restarts_after_a_part_payment()
    {
        var s = await ServicingHarness.CreateAsync(3);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);
        var before = await s.Collections.PrescriptionAsync(s.Loan, default);
        Assert.Equal("Running", before.Status);

        await s.Payments.RecordAsync(s.Loan.Id, 50m, TestDb.Today, PaymentMethod.Eft, "part", default);
        var after = await s.Collections.PrescriptionAsync(s.Loan, default);

        Assert.True(after.Date > before.Date);
    }
}

public class OversightServiceTests
{
    [Fact]
    public async Task The_daily_test_raises_one_exception_for_an_unanswered_dispute_and_clears_it_when_answered()
    {
        var s = await ServicingHarness.CreateAsync(1);
        var dispute = (await s.Disputes.OpenAsync(s.Loan.Id, RequestChannel.Email, "Wrong", null, 10m, TestDb.Today.AddDays(-40), default)).Value!;

        var run1 = await s.Monitor.RunAsync(TestDb.Today, default);
        var run2 = await s.Monitor.RunAsync(TestDb.Today, default);

        Assert.True(run1.Findings > 0);
        var t04 = await s.Db.ComplianceExceptions.Where(e => e.TestId == "T04").ToListAsync();
        Assert.Single(t04);
        Assert.Equal(Severity.High, t04[0].Severity);
        Assert.Equal(run1.OpenExceptions, run2.OpenExceptions);

        await s.Disputes.AnswerAsync(dispute.Id, false, "Answered", null, default);
        await s.Monitor.RunAsync(TestDb.Today, default);
        Assert.Equal(ExceptionStatus.Resolved, (await s.Db.ComplianceExceptions.SingleAsync(e => e.TestId == "T04")).Status);
    }

    [Fact]
    public async Task The_ledger_and_audit_chains_are_clean_on_a_healthy_book()
    {
        var s = await ServicingHarness.CreateAsync(1);
        await s.Payments.RecordAsync(s.Loan.Id, 100m, TestDb.Today, PaymentMethod.Eft, "p", default);

        var findings = await s.Monitor.TestAsync(TestDb.Today, default);

        Assert.DoesNotContain(findings, f => f.Severity == Severity.Critical);
    }

    [Fact]
    public async Task Metrics_carry_definitions_and_the_evidence_extract_contains_the_trail()
    {
        var s = await ServicingHarness.CreateAsync(1);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);

        var metrics = await s.Monitor.MetricsAsync(TestDb.Today, default);
        var evidence = await s.Monitor.EvidenceAsync(s.Loan.Id, default);

        Assert.All(metrics, m => Assert.False(string.IsNullOrWhiteSpace(m.Definition)));
        Assert.Equal(1m, metrics.Single(m => m.Key == "loans.open").Value);
        Assert.True(evidence.Ok);
    }

    [Fact]
    public void Marketing_choices_are_respected_per_channel_and_figures_must_be_merged_from_the_product()
    {
        var pref = new MarketingPreference { OptOutTelemarketing = true, DeclineLimitIncreases = true };

        Assert.NotNull(MarketingService.BlockReason(pref, CommunicationKind.Advertisement, "Phone"));
        Assert.NotNull(MarketingService.BlockReason(pref, CommunicationKind.Solicitation, "Email"));
        Assert.Null(MarketingService.BlockReason(pref, CommunicationKind.Advertisement, "Email"));
        Assert.Null(MarketingService.BlockReason(null, CommunicationKind.Advertisement, "Phone"));
        Assert.NotNull(MarketingService.TypedFigures("Borrow at 5% a month"));
        Assert.Null(MarketingService.TypedFigures("Borrow at {{FirstLoanRate}}% a month"));
        Assert.Equal("Borrow at 5% a month", MarketingService.Render("Borrow at {{FirstLoanRate}}% a month", new LoanProduct { FirstLoanMonthlyRatePercent = 5m }));
    }

    [Fact]
    public async Task A_message_is_blocked_when_the_product_pricing_changes_after_approval()
    {
        var s = await ServicingHarness.CreateAsync();
        var author = new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(7, "author"));
        var approver = new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(8, "approver"));
        var item = (await author.CreateAsync(CommunicationKind.Advertisement, "Offer", "Rates from {{FirstLoanRate}}%", s.H.Product.Id, "Email", default)).Value!;
        Assert.False((await author.ApproveAsync(item.Id, default)).Ok);
        Assert.True((await approver.ApproveAsync(item.Id, default)).Ok);

        var sent = await approver.SendAsync(item.Id, [s.Loan.CustomerId], default);
        Assert.True(sent.Ok, sent.Error);

        s.H.Product.FirstLoanMonthlyRatePercent += 1m;
        await s.Db.SaveChangesAsync();
        var blocked = await approver.SendAsync(item.Id, [s.Loan.CustomerId], default);

        Assert.False(blocked.Ok);
        Assert.Equal(CommunicationStatus.Draft, (await s.Db.CommunicationItems.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task An_opted_out_customer_gets_a_blocked_send_record_not_a_message()
    {
        var s = await ServicingHarness.CreateAsync();
        var marketing = new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(8, "approver"));
        await marketing.SavePreferenceAsync(s.Loan.CustomerId, false, false, true, false, "Staff", default);
        var item = (await new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(7, "a")).CreateAsync(
            CommunicationKind.Advertisement, "Offer", "Rates from {{FirstLoanRate}}%", s.H.Product.Id, "Email", default)).Value!;
        await marketing.ApproveAsync(item.Id, default);

        var sends = (await marketing.SendAsync(item.Id, [s.Loan.CustomerId], default)).Value!;

        Assert.True(sends.Single().Blocked);
    }

    [Fact]
    public async Task Signing_at_a_private_dwelling_is_refused()
    {
        Assert.NotNull(SigningPlaceRules.Check("At the customer's home"));
        Assert.NotNull(SigningPlaceRules.Check("Private dwelling"));
        Assert.Null(SigningPlaceRules.Check("Durban branch"));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_deletion_is_refused_while_a_loan_is_open_or_a_hold_applies()
    {
        var s = await ServicingHarness.CreateAsync();
        var records = new RecordsService(s.Db, s.Parameters, s.Days, s.User);

        Assert.False((await records.RequestDeletionAsync(s.Loan.CustomerId, "Consumer asked", default)).Ok);

        s.Loan.Status = LoanStatus.Closed;
        s.Loan.ClosedOn = TestDb.Today.AddYears(-10);
        await s.Db.SaveChangesAsync();
        await records.PlaceHoldAsync(s.Loan.CustomerId, null, "Litigation", default);
        Assert.False((await records.RequestDeletionAsync(s.Loan.CustomerId, "Consumer asked", default)).Ok);
    }

    [Fact]
    public async Task A_deletion_erases_personal_details_after_a_second_person_approves()
    {
        var s = await ServicingHarness.CreateAsync();
        s.Loan.Status = LoanStatus.Closed;
        s.Loan.ClosedOn = TestDb.Today.AddYears(-10);
        await s.Db.SaveChangesAsync();
        var records = new RecordsService(s.Db, s.Parameters, s.Days, s.User);
        var request = (await records.RequestDeletionAsync(s.Loan.CustomerId, "Consumer asked", default)).Value!;

        Assert.Equal(403, (await records.DecideAsync(request.Id, true, default)).Status);
        var approved = await new RecordsService(s.Db, s.Parameters, s.Days, new TestUser(8, "second")).DecideAsync(request.Id, true, default);

        Assert.True(approved.Ok, approved.Error);
        Assert.Equal("Deleted", (await s.Db.Customers.AsNoTracking().SingleAsync()).FirstName);
        Assert.NotNull(approved.Value!.CertificateHash);
    }

    [Fact]
    public async Task A_default_is_held_for_the_pre_listing_notice_and_a_challenge_stops_reporting()
    {
        var s = await ServicingHarness.CreateAsync();
        var bureau = new BureauService(s.Db, new MockBureauAdapter(), s.Days, s.Parameters, s.User);

        var held = await bureau.QueueAsync(s.Loan, BureauEventType.Default, TestDb.Today, default);
        Assert.Equal(BureauStatus.Held, held.Status);
        Assert.Equal(0, await bureau.SubmitDueAsync(TestDb.Today, default));

        var notice = (await bureau.SendPreListingNoticeAsync(s.Loan.Id, "Arrears", default)).Value!;
        Assert.Equal(0, await bureau.SubmitDueAsync(TestDb.Today, default));
        Assert.Equal(1, await bureau.SubmitDueAsync(notice.HoldUntil, default));

        var payment = await bureau.QueueAsync(s.Loan, BureauEventType.PaymentMade, TestDb.Today, default);
        var challenge = (await bureau.RaiseChallengeAsync(s.Loan.Id, "Not mine", default)).Value!;
        Assert.Equal(BureauStatus.Held, (await s.Db.BureauEvents.AsNoTracking().SingleAsync(e => e.Id == payment.Id)).Status);
        Assert.Equal(0, await bureau.SubmitDueAsync(TestDb.Today, default));

        Assert.False((await bureau.ResolveChallengeAsync(challenge.Id, false, "", default)).Ok);
        await bureau.ResolveChallengeAsync(challenge.Id, false, "Searched the agreement and ledger", default);
        Assert.Equal(1, await bureau.SubmitDueAsync(TestDb.Today, default));
    }

    [Fact]
    public async Task A_complaint_needs_its_root_cause_before_it_can_be_closed()
    {
        var s = await ServicingHarness.CreateAsync();
        var complaints = new ComplaintService(s.Db, new FakeSequences(), s.Days, s.Parameters, s.Rights, s.User);
        var c = (await complaints.OpenAsync(s.Loan.CustomerId, [s.Loan.Id], "Fees", "Charged twice", "Email", null, default)).Value!;

        Assert.False((await complaints.CloseAsync(c.Id, default)).Ok);
        await complaints.ResolveAsync(c.Id, "Refunded", 60m, null, default);
        Assert.False((await complaints.CloseAsync(c.Id, default)).Ok);
        await complaints.ResolveAsync(c.Id, "Refunded", 60m, "Duplicate debit order run", default);

        Assert.True((await complaints.CloseAsync(c.Id, default)).Ok);
        Assert.False((await complaints.RouteAsync(c.Id, ComplaintRoute.Ombud, "OMB-1", null, default)).Ok);
    }

    [Fact]
    public async Task A_complaint_routed_to_an_ombud_blocks_enforcement()
    {
        var s = await ServicingHarness.CreateAsync(3);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);
        await s.Collections.SetNoticePreferenceAsync(s.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        var notice = (await s.Collections.CreateNoticeAsync(s.Loan.Id, default)).Value!;
        await s.Collections.RecordDeliveryAsync(notice.Id, "RR1", "Post office confirmation", null, null, TestDb.Today.AddDays(-30), default);
        Assert.True((await s.Collections.CheckEligibilityAsync(s.Loan.Id, default)).Value!.Eligible);

        var complaints = new ComplaintService(s.Db, new FakeSequences(), s.Days, s.Parameters, s.Rights, s.User);
        var c = (await complaints.OpenAsync(s.Loan.CustomerId, [s.Loan.Id], "Collections", "Harassment", "Email", null, default)).Value!;
        await complaints.RouteAsync(c.Id, ComplaintRoute.Ombud, "OMB-77", null, default);

        Assert.False((await s.Collections.CheckEligibilityAsync(s.Loan.Id, default)).Value!.Eligible);
    }
}
