using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class AllocationEngineTests
{
    private static List<RepaymentSchedule> ThreeRows(DateOnly first) =>
    [
        new() { InstallmentNumber = 1, DueDate = first, PrincipalDue = 500, InterestDue = 100, FeesDue = 60 },
        new() { InstallmentNumber = 2, DueDate = first.AddMonths(1), PrincipalDue = 500, InterestDue = 80, FeesDue = 60 },
        new() { InstallmentNumber = 3, DueDate = first.AddMonths(2), PrincipalDue = 500, InterestDue = 40, FeesDue = 60 }
    ];

    [Fact]
    public void Interest_is_paid_before_fees_and_fees_before_principal()
    {
        var rows = ThreeRows(new DateOnly(2025, 1, 15));

        var lines = AllocationEngine.Allocate(rows, 120m, new DateOnly(2025, 1, 15), 5m, OverpaymentRule.ReduceTerm);

        Assert.Equal(100m, rows[0].InterestPaid);
        Assert.Equal(20m, rows[0].FeesPaid);
        Assert.Equal(0m, rows[0].PrincipalPaid);
        Assert.Equal(120m, lines.Sum(l => l.InterestAmount + l.FeesAmount + l.PrincipalAmount));
    }

    [Fact]
    public void Interest_on_every_overdue_instalment_is_paid_before_any_fee()
    {
        var rows = ThreeRows(new DateOnly(2025, 1, 15));

        AllocationEngine.Allocate(rows, 250m, new DateOnly(2025, 2, 20), 5m, OverpaymentRule.ReduceTerm);

        Assert.Equal(100m, rows[0].InterestPaid);
        Assert.Equal(80m, rows[1].InterestPaid);
        Assert.Equal(60m, rows[0].FeesPaid);
        Assert.Equal(10m, rows[1].FeesPaid);
        Assert.Equal(0m, rows[0].PrincipalPaid);
    }

    [Fact]
    public void A_prepayment_reduces_the_last_instalments_first_when_the_rule_shortens_the_term()
    {
        var rows = ThreeRows(new DateOnly(2025, 1, 15));

        AllocationEngine.Allocate(rows, 660m + 200m, new DateOnly(2025, 1, 15), 5m, OverpaymentRule.ReduceTerm);

        Assert.Equal(500m, rows[0].PrincipalPaid);
        Assert.Equal(0m, rows[1].PrincipalPaid);
        Assert.Equal(200m, rows[2].PrincipalPaid);
    }

    [Fact]
    public void A_prepayment_reduces_the_next_instalments_when_the_rule_keeps_the_term()
    {
        var rows = ThreeRows(new DateOnly(2025, 1, 15));

        AllocationEngine.Allocate(rows, 660m + 200m, new DateOnly(2025, 1, 15), 5m, OverpaymentRule.ReduceInstalment);

        Assert.Equal(200m, rows[1].PrincipalPaid);
        Assert.Equal(0m, rows[2].PrincipalPaid);
    }

    [Fact]
    public void Interest_to_come_is_recalculated_on_the_principal_that_is_left()
    {
        var rows = ThreeRows(new DateOnly(2025, 1, 15));

        AllocationEngine.Allocate(rows, 660m + 500m, new DateOnly(2025, 1, 15), 5m, OverpaymentRule.ReduceInstalment);

        // Instalment 2 is fully prepaid, so interest is on the 500 still owed from instalment 3; no balance is left after that.
        Assert.Equal(25m, rows[1].InterestDue);
        Assert.Equal(25m, rows[2].InterestDue);
    }

    [Fact]
    public void Nothing_more_is_charged_once_the_balance_is_cleared_but_an_initiation_share_stays_owed()
    {
        var rows = ThreeRows(new DateOnly(2025, 1, 15));
        rows[0].FeesDue = 60m + 100m; rows[0].InitiationFeeShare = 100m;

        AllocationEngine.Allocate(rows, 760m + 1000m, new DateOnly(2025, 1, 15), 5m, OverpaymentRule.ReduceTerm);

        Assert.Equal(0m, rows[1].InterestDue);
        Assert.Equal(0m, rows[2].InterestDue);
        Assert.Equal(0m, rows[2].FeesDue);
    }
}

public class SettlementTests
{
    private static List<RepaymentSchedule> Rows(DateOnly first) =>
    [
        new() { InstallmentNumber = 1, DueDate = first, PrincipalDue = 500, InterestDue = 100, FeesDue = 60 },
        new() { InstallmentNumber = 2, DueDate = first.AddMonths(1), PrincipalDue = 500, InterestDue = 80, FeesDue = 60 },
        new() { InstallmentNumber = 3, DueDate = first.AddMonths(2), PrincipalDue = 500, InterestDue = 40, FeesDue = 60 }
    ];

    [Fact]
    public void On_a_due_date_the_instalment_due_is_included_and_later_interest_is_not()
    {
        var result = SettlementCalculator.Calculate(Rows(new DateOnly(2025, 2, 15)), new DateOnly(2025, 2, 15), new DateOnly(2025, 1, 15));

        Assert.Equal(1500m + 100m + 60m, result.Value);
    }

    [Fact]
    public void Mid_cycle_the_interest_earned_so_far_is_added_pro_rata()
    {
        // 14 of 28 days of the second period have passed: half of the 80 interest.
        var rows = Rows(new DateOnly(2025, 2, 1));
        rows[0].PrincipalPaid = 500; rows[0].InterestPaid = 100; rows[0].FeesPaid = 60;

        var result = SettlementCalculator.Calculate(rows, new DateOnly(2025, 2, 15), new DateOnly(2025, 1, 1));

        Assert.Equal(40m, result.AccruedInterest);
        Assert.Equal(1000m + 40m, result.Value);
    }

    [Fact]
    public void An_unpaid_initiation_fee_share_is_still_owed_on_a_settlement_before_it_falls_due()
    {
        var rows = Rows(new DateOnly(2025, 2, 1));
        rows[2].FeesDue = 60m + 50m; rows[2].InitiationFeeShare = 50m;

        var result = SettlementCalculator.Calculate(rows, new DateOnly(2025, 2, 1), new DateOnly(2025, 1, 1));

        Assert.Equal(50m, result.InitiationFeeOwed);
    }

    [Fact]
    public void A_settlement_on_a_weekend_uses_that_date()
    {
        var saturday = new DateOnly(2025, 2, 8);
        var result = SettlementCalculator.Calculate(Rows(new DateOnly(2025, 2, 15)), saturday, new DateOnly(2025, 1, 15));

        Assert.True(result.AccruedInterest > 0m);
    }

    [Fact]
    public void Paying_the_settlement_value_clears_every_instalment()
    {
        var rows = Rows(new DateOnly(2025, 2, 1));
        var asAt = new DateOnly(2025, 2, 15);
        var start = new DateOnly(2025, 1, 1);
        var value = SettlementCalculator.Calculate(rows, asAt, start).Value;

        SettlementCalculator.Prepare(rows, asAt, start);
        var allocations = AllocationEngine.Settle(rows, asAt);

        Assert.Equal(value, allocations.Sum(a => a.InterestAmount + a.FeesAmount + a.PrincipalAmount));
        Assert.All(rows, r => Assert.Equal(0m, r.Outstanding));
    }
}

public class PaymentAndLedgerTests
{
    private static async Task<(OriginationHarness H, Loan Loan, PaymentService Payments, LedgerService Ledger)> SignedLoan(
        InsuranceCover insurance = InsuranceCover.None, int monthsAgo = 0)
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync(insurance);
        var signed = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);
        Assert.True(signed.Ok, signed.Error);

        var loan = await h.Db.Loans.Include(l => l.Schedule).SingleAsync();
        if (monthsAgo > 0)
        {
            // Move the loan back in time so instalments are due.
            loan.DisbursementDate = loan.DisbursementDate.AddMonths(-monthsAgo);
            foreach (var r in loan.Schedule) r.DueDate = r.DueDate.AddMonths(-monthsAgo);
            loan.ScheduleBaseJson = ScheduleSnapshot.Write(loan.Schedule);
            await h.Db.SaveChangesAsync();
        }

        var user = new TestUser(7, "officer");
        var ledger = new LedgerService(h.Db, user);
        return (h, loan, new PaymentService(h.Db, user, new RegulatoryParameters(h.Db), ledger), ledger);
    }

    [Fact]
    public async Task Signing_stores_the_base_schedule_and_the_initiation_share()
    {
        var (_, loan, _, _) = await SignedLoan();

        Assert.NotEqual("[]", loan.ScheduleBaseJson);
        Assert.Equal(265m, loan.Schedule.Sum(r => r.InitiationFeeShare));
    }

    [Fact]
    public async Task A_payment_is_allocated_interest_then_fees_then_principal_and_posted_to_the_ledger()
    {
        var (h, loan, payments, ledger) = await SignedLoan(monthsAgo: 1);
        var first = loan.Schedule.OrderBy(r => r.InstallmentNumber).First();

        var result = await payments.RecordAsync(loan.Id, first.InterestDue + 10m, TestDb.Today, PaymentMethod.Eft, "ref", default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(first.InterestDue, result.Value!.InterestAllocated);
        Assert.Equal(10m, result.Value.FeesAllocated);
        Assert.Equal(0m, result.Value.PrincipalAllocated);
        var entries = await ledger.EntriesAsync(loan.Id, default);
        Assert.Contains(entries, e => e.Direction == LedgerDirection.Credit && e.PaymentId == result.Value.Id);
        Assert.Contains(entries, e => e.Type == LedgerType.Disbursement && e.AmountCents == 200000);
    }

    [Fact]
    public async Task The_ledger_balance_matches_the_money_owed_on_the_schedule_for_what_has_fallen_due()
    {
        var (h, loan, payments, ledger) = await SignedLoan(monthsAgo: 1);
        await ledger.SyncAsync(loan, TestDb.Today, default);
        await h.Db.SaveChangesAsync();

        var entries = await ledger.EntriesAsync(loan.Id, default);
        var due = loan.Schedule.Where(r => r.DueDate <= TestDb.Today).Sum(r => r.InterestDue + r.FeesDue);
        Assert.Equal(LedgerService.Cents(2000m + due), LedgerService.Balance(entries));
    }

    [Fact]
    public async Task Syncing_twice_posts_nothing_new()
    {
        var (h, loan, _, ledger) = await SignedLoan(monthsAgo: 1);
        await ledger.SyncAsync(loan, TestDb.Today, default);
        await h.Db.SaveChangesAsync();

        var again = await ledger.SyncAsync(loan, TestDb.Today, default);

        Assert.Equal(0, again);
    }

    [Fact]
    public async Task A_reversed_payment_is_undone_by_new_entries_and_nothing_is_deleted()
    {
        var (h, loan, payments, ledger) = await SignedLoan(monthsAgo: 2);
        var paid = await payments.RecordAsync(loan.Id, 300m, TestDb.Today, PaymentMethod.DebitOrder, null, default);
        var before = (await ledger.EntriesAsync(loan.Id, default)).Count;
        var balanceBefore = LedgerService.Balance(await ledger.EntriesAsync(loan.Id, default));

        var reversed = await payments.ReverseAsync(paid.Value!.Id, "Debit order returned unpaid", default);

        Assert.True(reversed.Ok, reversed.Error);
        var after = await ledger.EntriesAsync(loan.Id, default);
        Assert.True(after.Count > before);
        Assert.Contains(after, e => e.ReversesEntryId is not null);
        Assert.Equal(balanceBefore + 30000, LedgerService.Balance(after));
        Assert.All((await h.Db.RepaymentSchedules.Where(r => r.LoanId == loan.Id).ToListAsync()), r => Assert.Equal(0m, r.TotalPaid));
        Assert.Null(LedgerService.FirstBrokenEntry(after));
    }

    [Fact]
    public async Task Reversing_a_payment_twice_is_refused()
    {
        var (_, loan, payments, _) = await SignedLoan(monthsAgo: 2);
        var paid = await payments.RecordAsync(loan.Id, 300m, TestDb.Today, PaymentMethod.Eft, null, default);
        await payments.ReverseAsync(paid.Value!.Id, "Returned", default);

        var again = await payments.ReverseAsync(paid.Value.Id, "Returned", default);

        Assert.False(again.Ok);
    }

    [Fact]
    public async Task A_ledger_entry_cannot_be_edited_or_deleted()
    {
        var (h, loan, _, ledger) = await SignedLoan(monthsAgo: 1);
        await ledger.SyncAsync(loan, TestDb.Today, default);
        await h.Db.SaveChangesAsync();

        var entry = await h.Db.LedgerEntries.FirstAsync();
        entry.AmountCents = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_tampered_entry_breaks_the_hash_chain()
    {
        var (h, loan, _, ledger) = await SignedLoan(monthsAgo: 1);
        await ledger.SyncAsync(loan, TestDb.Today, default);
        await h.Db.SaveChangesAsync();

        var entries = await ledger.EntriesAsync(loan.Id, default);
        entries[1].AmountCents += 1;

        Assert.Equal(entries[1].Id, LedgerService.FirstBrokenEntry(entries));
    }

    [Fact]
    public async Task Paying_more_than_the_settlement_value_is_refused()
    {
        var (_, loan, payments, _) = await SignedLoan();

        var result = await payments.RecordAsync(loan.Id, 99_999m, TestDb.Today, PaymentMethod.Eft, null, default);

        Assert.False(result.Ok);
        Assert.Equal(422, result.Status);
    }

    [Fact]
    public async Task Paying_the_settlement_value_closes_the_loan_and_queues_a_refund_of_unused_insurance()
    {
        var (h, loan, payments, ledger) = await SignedLoan(InsuranceCover.Life);
        var settlement = SettlementCalculator.Calculate(loan.Schedule, TestDb.Today, loan.DisbursementDate);

        var result = await payments.RecordAsync(loan.Id, settlement.Value, TestDb.Today, PaymentMethod.Eft, "Early settlement", default);

        Assert.True(result.Ok, result.Error);
        var stored = await h.Db.Loans.Include(l => l.Schedule).SingleAsync();
        Assert.Equal(LoanStatus.Settled, stored.Status);
        Assert.Equal(TestDb.Today, stored.ClosedOn);
        Assert.Equal(0m, stored.TotalOutstanding);
        var refund = await h.Db.StaffTasks.SingleAsync(t => t.Kind == TaskKind.Refund);
        Assert.Equal(3 * stored.InsurancePremium, refund.Amount);
    }

    [Fact]
    public async Task Reversing_the_settlement_payment_reopens_the_loan()
    {
        var (h, loan, payments, _) = await SignedLoan();
        var settlement = SettlementCalculator.Calculate(loan.Schedule, TestDb.Today, loan.DisbursementDate);
        var paid = await payments.RecordAsync(loan.Id, settlement.Value, TestDb.Today, PaymentMethod.Eft, null, default);

        await payments.ReverseAsync(paid.Value!.Id, "Payment bounced", default);

        var stored = await h.Db.Loans.SingleAsync();
        Assert.Equal(LoanStatus.Active, stored.Status);
        Assert.Null(stored.ClosedOn);
    }

    [Fact]
    public async Task A_back_dated_payment_is_applied_in_date_order_when_the_loan_is_replayed()
    {
        var (h, loan, payments, _) = await SignedLoan(monthsAgo: 2);
        await payments.RecordAsync(loan.Id, 400m, TestDb.Today, PaymentMethod.Eft, "later", default);
        var earlier = await payments.RecordAsync(loan.Id, 200m, TestDb.Today.AddDays(-20), PaymentMethod.Eft, "earlier", default);
        var third = await payments.RecordAsync(loan.Id, 50m, TestDb.Today, PaymentMethod.Eft, "third", default);

        await payments.ReverseAsync(third.Value!.Id, "Captured in error", default);

        var stored = await h.Db.Loans.Include(l => l.Schedule).SingleAsync();
        Assert.Equal(600m, stored.Schedule.Sum(r => r.TotalPaid));
        Assert.True(earlier.Ok, earlier.Error);
    }
}
