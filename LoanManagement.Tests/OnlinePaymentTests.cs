using System.Text;
using System.Text.Json;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class ConsumerPaymentRuleTests
{
    [Theory]
    [InlineData("ProcessingFee")]
    [InlineData("Surcharge")]
    [InlineData("ConvenienceFee")]
    [InlineData("GatewayCharge")]
    [InlineData("Fee")]
    public void A_charge_that_is_not_a_section_101_charge_is_rejected_on_a_consumer_payment(string type)
    {
        var decision = ConsumerPaymentRules.Check(500m, 500m, [new ChargeRequest(type, 5m)]);

        Assert.False(decision.Allowed);
        Assert.Equal("PAYMENT_CHARGE_NOT_ALLOWED", decision.Code);
        Assert.Contains("company pays", decision.Message);
    }

    [Fact]
    public void The_charge_catalogue_itself_does_not_know_a_processing_fee()
    {
        Assert.False(ChargeCatalogue.Check(new ChargeRequest("PaymentProcessingFee", 5m)).Allowed);
        Assert.False(ChargeCatalogue.Types.ContainsKey("PaymentProcessingFee"));
    }

    [Fact]
    public void A_gateway_amount_that_differs_from_the_chosen_amount_is_rejected_whether_higher_or_lower()
    {
        Assert.Equal("GATEWAY_AMOUNT_DIFFERS", ConsumerPaymentRules.Check(500m, 505m).Code);
        Assert.Equal("GATEWAY_AMOUNT_DIFFERS", ConsumerPaymentRules.Check(500m, 495m).Code);
        Assert.Equal("GATEWAY_AMOUNT_DIFFERS", ConsumerPaymentRules.Check(500m, 500.01m).Code);
    }

    [Fact]
    public void A_payment_of_exactly_the_chosen_amount_with_no_extra_charge_is_allowed()
    {
        Assert.True(ConsumerPaymentRules.Check(500m, 500m).Allowed);
        Assert.True(ConsumerPaymentRules.Check(500m, 500m, []).Allowed);
        Assert.Contains("no fee", ConsumerPaymentRules.NoChargeStatement);
    }

    [Fact]
    public void A_contract_charge_still_goes_through_its_own_cap_check()
    {
        Assert.True(ConsumerPaymentRules.Check(500m, 500m, [new ChargeRequest("ServiceFee", 60m, Cap: 60m)]).Allowed);
        Assert.Equal("ABOVE_CAP", ConsumerPaymentRules.Check(500m, 500m, [new ChargeRequest("ServiceFee", 70m, Cap: 60m)]).Code);
    }

    [Fact]
    public void The_signature_is_valid_only_for_the_same_secret_and_body()
    {
        var signature = GatewaySignature.Sign("secret", "{\"a\":1}");

        Assert.True(GatewaySignature.IsValid("secret", "{\"a\":1}", signature));
        Assert.True(GatewaySignature.IsValid("secret", "{\"a\":1}", signature.ToUpperInvariant()));
        Assert.False(GatewaySignature.IsValid("secret", "{\"a\":2}", signature));
        Assert.False(GatewaySignature.IsValid("other", "{\"a\":1}", signature));
        Assert.False(GatewaySignature.IsValid("secret", "{\"a\":1}", "deadbeef"));
        Assert.False(GatewaySignature.IsValid("secret", "{\"a\":1}", null));
        Assert.False(GatewaySignature.IsValid("", "{\"a\":1}", GatewaySignature.Sign("", "{\"a\":1}")));
        Assert.False(GatewaySignature.IsValid(null, "{\"a\":1}", signature));
    }

    [Theory]
    [InlineData(LendingMode.Production, true, false, true)]
    [InlineData(LendingMode.Blocked, true, false, true)]
    [InlineData(LendingMode.Sandbox, true, false, false)]
    [InlineData(LendingMode.Sandbox, true, true, false)]
    [InlineData(LendingMode.Sandbox, false, false, true)]
    [InlineData(LendingMode.Production, false, true, true)]
    [InlineData(LendingMode.Production, false, false, false)]
    [InlineData(LendingMode.Blocked, false, false, false)]
    public void The_gateway_is_refused_when_a_mock_would_be_used_outside_test_mode_or_a_live_one_inside_it(LendingMode mode, bool mock, bool testLoan, bool refused)
    {
        Assert.Equal(refused, ConsumerPaymentRules.GatewayRefusal(mode, mock, testLoan) is not null);
    }

    [Fact]
    public void A_settlement_date_must_be_today_or_within_thirty_days()
    {
        var today = new DateOnly(2026, 3, 10);

        Assert.Null(SettlementDateRules.Validate(today, today));
        Assert.Null(SettlementDateRules.Validate(today.AddDays(30), today));
        Assert.NotNull(SettlementDateRules.Validate(today.AddDays(-1), today));
        Assert.NotNull(SettlementDateRules.Validate(today.AddDays(31), today));
    }
}

public class OnlinePaymentServiceTests
{
    private static async Task<PayoutHarness> ArrearsAsync(LendingMode mode = LendingMode.Sandbox, bool paymentMock = true) =>
        await PayoutHarness.CreateAsync(mode, paymentMock: paymentMock, monthsAgo: 2);

    [Fact]
    public async Task A_payment_is_posted_through_the_existing_service_with_the_date_received_and_shows_the_allocation()
    {
        var h = await ArrearsAsync();
        var interestDue = h.Loan.Schedule.OrderBy(r => r.InstallmentNumber).First().InterestDue;

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 50m, OnlinePaymentMethod.InstantEft, "key-1", null, default);

        Assert.True(result.Ok, result.Error);
        var view = result.Value!;
        Assert.Equal(OnlinePaymentStatus.Succeeded, view.Status);
        Assert.Equal(50m, view.Interest);
        Assert.Equal(0m, view.Fees);
        Assert.Equal(0m, view.Principal);
        Assert.True(interestDue > 50m);
        var payment = await h.Db.Payments.Include(p => p.Allocations).SingleAsync();
        Assert.Equal(TestDb.Today, payment.PaymentDate);
        Assert.Equal(PaymentMethod.Eft, payment.Method);
        Assert.Equal(view.Reference, payment.Reference);
        Assert.Equal(50m, payment.Amount);
        Assert.Equal(50m, payment.InterestAllocated);
        Assert.Equal(h.Customer.Id, (await h.Db.OnlinePayments.SingleAsync()).CustomerId);
        Assert.Equal(payment.Id, (await h.Db.OnlinePayments.SingleAsync()).PaymentId);
        Assert.Contains("interest R50.00", view.Message);

        var entries = await h.S.Ledger.EntriesAsync(h.Loan.Id, default);
        Assert.Contains(entries, e => e.PaymentId == payment.Id && e.AmountCents == 5000 && e.Type == LedgerType.PaymentInterest);
    }

    [Fact]
    public async Task A_card_payment_is_recorded_as_a_card_payment()
    {
        var h = await ArrearsAsync();

        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 20m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(PaymentMethod.Card, (await h.Db.Payments.SingleAsync()).Method);
    }

    [Fact]
    public async Task A_payment_is_applied_to_interest_then_fees_then_principal_and_any_amount_is_accepted_even_before_the_due_date()
    {
        var h = await PayoutHarness.CreateAsync();
        var first = h.Loan.Schedule.OrderBy(r => r.InstallmentNumber).First();
        Assert.True(first.DueDate > TestDb.Today);

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 300m, OnlinePaymentMethod.InstantEft, null, null, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(OnlinePaymentStatus.Succeeded, result.Value!.Status);
        Assert.Equal(300m, result.Value.Interest + result.Value.Fees + result.Value.Principal);
        Assert.True(result.Value.Principal > 0m);
        var payment = await h.Db.Payments.SingleAsync();
        Assert.Equal(300m, payment.Amount);
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("1")]
    [InlineData("49.99")]
    public async Task Any_small_amount_can_be_paid(string amount)
    {
        var h = await ArrearsAsync();

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), OnlinePaymentMethod.Card, null, null, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(OnlinePaymentStatus.Succeeded, result.Value!.Status);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.005")]
    [InlineData("999999")]
    public async Task An_invalid_or_too_large_amount_is_refused_before_the_gateway_is_called(string amount)
    {
        var h = await ArrearsAsync();

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(422, result.Status);
        Assert.Empty(h.PaymentGateway.Requests);
        Assert.Empty(h.Db.OnlinePayments);
    }

    [Fact]
    public async Task A_payment_with_a_processing_fee_or_surcharge_is_rejected_by_the_service_and_nothing_is_sent_to_the_gateway()
    {
        var h = await ArrearsAsync();

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default, [new ChargeRequest("ProcessingFee", 2.5m)]);

        Assert.Equal(422, result.Status);
        Assert.Contains("cannot be added", result.Error);
        Assert.Empty(h.PaymentGateway.Requests);
        Assert.Empty(h.Db.Payments);
        Assert.Empty(h.Db.OnlinePayments);
    }

    [Fact]
    public async Task The_gateway_is_asked_for_exactly_the_amount_the_consumer_chose()
    {
        var h = await ArrearsAsync();

        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 123.45m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(123.45m, h.PaymentGateway.Requests.Single().Amount);
    }

    [Fact]
    public async Task If_the_gateway_took_more_than_chosen_nothing_is_posted_and_staff_are_told()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Charge = 105m;

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(OnlinePaymentStatus.NeedsReview, result.Value!.Status);
        Assert.Empty(h.Db.Payments);
        var task = await h.Db.StaffTasks.SingleAsync();
        Assert.Equal(TaskKind.PaymentReview, task.Kind);
        Assert.Equal(105m, task.Amount);
        Assert.Contains("does not equal", (await h.Db.OnlinePayments.SingleAsync()).FailureReason);
    }

    [Fact]
    public async Task A_failed_payment_posts_nothing_and_the_consumer_is_told()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Status = GatewayStatus.Failed;
        var balance = h.Loan.TotalOutstanding;

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(OnlinePaymentStatus.Failed, result.Value!.Status);
        Assert.Contains("Nothing was taken", result.Value.Message);
        Assert.Empty(h.Db.Payments);
        Assert.Empty(h.Db.LedgerEntries.Where(e => e.PaymentId != null));
        Assert.Equal(balance, (await h.Db.Loans.AsNoTracking().SingleAsync()).TotalOutstanding);
        Assert.Contains(h.Messages.Sent, m => m.Subject == "Your payment did not go through");
    }

    [Fact]
    public async Task A_gateway_that_cannot_be_reached_takes_nothing()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Unreachable = true;

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(502, result.Status);
        Assert.Contains("nothing was taken", result.Error);
        Assert.Empty(h.Db.OnlinePayments);
        Assert.Empty(h.Db.Payments);
    }

    [Fact]
    public async Task A_pending_payment_posts_nothing_until_the_signed_callback_arrives_and_a_repeat_callback_posts_nothing_more()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Status = GatewayStatus.Pending;
        var started = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;
        Assert.Equal(OnlinePaymentStatus.Pending, started.Status);
        Assert.Empty(h.Db.Payments);

        var first = await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Succeeded", null, 100m), default);
        var second = await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Succeeded", null, 100m), default);
        var third = await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "succeeded", null, null), default);

        Assert.Equal(OnlinePaymentStatus.Succeeded, first.Value!.Status);
        Assert.Equal(OnlinePaymentStatus.Succeeded, second.Value!.Status);
        Assert.Equal(OnlinePaymentStatus.Succeeded, third.Value!.Status);
        Assert.Single(h.Db.Payments);
        Assert.Equal(100m, (await h.Db.Payments.SingleAsync()).Amount);
        Assert.Equal(1, h.Db.LedgerEntries.Count(e => e.PaymentId != null && e.Type == LedgerType.PaymentInterest));
    }

    [Fact]
    public async Task A_pending_payment_that_then_fails_posts_nothing()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Status = GatewayStatus.Pending;
        var started = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;

        var failed = await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Failed", "Insufficient funds", null), default);
        var again = await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Failed", "Insufficient funds", null), default);

        Assert.Equal(OnlinePaymentStatus.Failed, failed.Value!.Status);
        Assert.Equal(OnlinePaymentStatus.Failed, again.Value!.Status);
        Assert.Empty(h.Db.Payments);
        Assert.Single(h.Messages.Sent, m => m.Subject == "Your payment did not go through");
    }

    [Fact]
    public async Task A_callback_for_a_pending_payment_that_took_a_fee_posts_nothing()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Status = GatewayStatus.Pending;
        var started = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;

        var result = await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Succeeded", null, 102.5m), default);

        Assert.Equal(OnlinePaymentStatus.NeedsReview, result.Value!.Status);
        Assert.Empty(h.Db.Payments);
    }

    [Fact]
    public async Task A_callback_with_an_unknown_reference_or_status_is_refused()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Status = GatewayStatus.Pending;
        var started = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;

        Assert.Equal(404, (await h.Online.HandleCallbackAsync(new GatewayCallback("NOPE", "Succeeded", null, null), default)).Status);
        Assert.Equal(422, (await h.Online.HandleCallbackAsync(new GatewayCallback("", "Succeeded", null, null), default)).Status);
        Assert.Equal(422, (await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Banana", null, null), default)).Status);
        Assert.Equal(422, (await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "99", null, null), default)).Status);
        Assert.Empty(h.Db.Payments);
    }

    [Fact]
    public async Task The_same_idempotency_key_never_charges_twice()
    {
        var h = await ArrearsAsync();

        var first = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, "same-key", null, default);
        var second = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, "same-key", null, default);

        Assert.Equal(first.Value!.Id, second.Value!.Id);
        Assert.Single(h.PaymentGateway.Requests);
        Assert.Single(h.Db.Payments);
        Assert.Single(h.Db.OnlinePayments);
    }

    [Fact]
    public async Task A_duplicate_gateway_reference_does_not_post_a_second_payment()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.FixedReference = "GW-SAME";

        var first = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);
        var second = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(first.Value!.Id, second.Value!.Id);
        Assert.Single(h.Db.Payments);
        Assert.Single(h.Db.OnlinePayments);
    }

    [Fact]
    public async Task A_gateway_reference_that_belongs_to_another_customer_is_refused()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.FixedReference = "GW-SAME";
        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);
        var intruder = await h.AddOtherCustomerAsync();
        h.Db.OnlinePayments.Add(new OnlinePayment
        {
            LoanId = h.Loan.Id, CustomerId = intruder.Id, Amount = 10m, Method = OnlinePaymentMethod.Card, GatewayReference = "GW-TAKEN", Status = OnlinePaymentStatus.Failed
        });
        await h.Db.SaveChangesAsync();
        h.PaymentGateway.FixedReference = "GW-TAKEN";

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(409, result.Status);
        Assert.Single(h.Db.Payments);
    }

    [Fact]
    public async Task A_reversed_payment_is_taken_out_of_the_loan_and_the_ledger_and_the_consumer_is_told()
    {
        var h = await ArrearsAsync();
        var before = h.Loan.TotalOutstanding;
        var posted = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;
        var balanceAfterPayment = LedgerService.Balance(await h.S.Ledger.EntriesAsync(h.Loan.Id, default));
        Assert.True((await h.Db.Loans.AsNoTracking().SingleAsync()).TotalOutstanding < before);

        var reversed = await h.Online.HandleCallbackAsync(new GatewayCallback(posted.Reference, "Reversed", "Returned by the bank", null), default);
        var again = await h.Online.HandleCallbackAsync(new GatewayCallback(posted.Reference, "Reversed", "Returned by the bank", null), default);

        Assert.Equal(OnlinePaymentStatus.Reversed, reversed.Value!.Status);
        Assert.Equal(OnlinePaymentStatus.Reversed, again.Value!.Status);
        var payment = await h.Db.Payments.SingleAsync();
        Assert.True(payment.IsReversed);
        Assert.Equal("Returned by the bank", payment.ReversalReason);
        Assert.Equal(before, (await h.Db.Loans.AsNoTracking().SingleAsync()).TotalOutstanding);
        var entries = await h.S.Ledger.EntriesAsync(h.Loan.Id, default);
        Assert.Contains(entries, e => e.ReversesEntryId != null);
        Assert.Equal(balanceAfterPayment + 10000, LedgerService.Balance(entries));
        Assert.Null(LedgerService.FirstBrokenEntry(entries));
        var notice = Assert.Single(h.Messages.Sent, m => m.Subject == "Your payment was reversed");
        Assert.Contains("R100.00", notice.Body);
        Assert.Contains(await h.Db.AuditLogs.ToListAsync(), a => a.Action == "OnlinePayment.Reversed");
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == "PaymentNotice");
    }

    [Fact]
    public async Task A_failure_message_after_a_success_is_treated_as_a_reversal()
    {
        var h = await ArrearsAsync();
        var posted = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;

        var result = await h.Online.HandleCallbackAsync(new GatewayCallback(posted.Reference, "Failed", "Chargeback", null), default);

        Assert.Equal(OnlinePaymentStatus.Reversed, result.Value!.Status);
        Assert.True((await h.Db.Payments.SingleAsync()).IsReversed);
    }

    [Fact]
    public async Task A_late_success_after_a_reversal_does_not_post_again()
    {
        var h = await ArrearsAsync();
        var posted = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;
        await h.Online.HandleCallbackAsync(new GatewayCallback(posted.Reference, "Reversed", null, null), default);

        var late = await h.Online.HandleCallbackAsync(new GatewayCallback(posted.Reference, "Succeeded", null, 100m), default);

        Assert.Equal(OnlinePaymentStatus.Reversed, late.Value!.Status);
        Assert.Single(h.Db.Payments);
    }

    [Fact]
    public async Task The_preview_shows_the_allocation_and_the_balances_before_and_after_without_changing_anything()
    {
        var h = await ArrearsAsync();
        var scheduleBefore = h.Loan.Schedule.Select(r => (r.InterestPaid, r.FeesPaid, r.PrincipalPaid)).ToList();

        var preview = (await h.Online.PreviewAsync(h.Customer.Id, h.Loan.Id, 250m, default)).Value!;

        Assert.Equal(250m, preview.Interest + preview.Fees + preview.Principal);
        Assert.True(preview.Interest > 0m);
        Assert.False(preview.Settles);
        Assert.Equal(250m, preview.Before.Total - preview.After.Total);
        Assert.Equal(preview.Interest, preview.Before.Interest - preview.After.Interest);
        Assert.Contains("Interest first", preview.OrderText);
        Assert.Contains("no fee", preview.NoFeeStatement);
        Assert.Equal(250m, preview.Lines.Sum(l => l.Interest + l.Fees + l.Principal));
        Assert.Empty(h.Db.Payments);
        Assert.Equal(scheduleBefore, (await h.Db.RepaymentSchedules.AsNoTracking().OrderBy(r => r.InstallmentNumber).ToListAsync()).Select(r => (r.InterestPaid, r.FeesPaid, r.PrincipalPaid)).ToList());

        var posted = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 250m, OnlinePaymentMethod.Card, null, null, default)).Value!;
        Assert.Equal(preview.Interest, posted.Interest);
        Assert.Equal(preview.Fees, posted.Fees);
        Assert.Equal(preview.Principal, posted.Principal);
    }

    [Fact]
    public async Task The_preview_of_the_whole_amount_owed_says_it_settles_the_loan()
    {
        var h = await ArrearsAsync();
        var options = (await h.Online.OptionsAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        var preview = (await h.Online.PreviewAsync(h.Customer.Id, h.Loan.Id, options.SettlementToday, default)).Value!;

        Assert.True(preview.Settles);
        Assert.Equal(0m, preview.After.Total);
        Assert.Equal(422, (await h.Online.PreviewAsync(h.Customer.Id, h.Loan.Id, options.SettlementToday + 0.01m, default)).Status);
    }

    [Fact]
    public async Task The_options_show_what_is_owed_the_no_fee_promise_and_the_allocation_order()
    {
        var h = await ArrearsAsync();

        var options = (await h.Online.OptionsAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        Assert.True(options.CanPay);
        Assert.True(options.Arrears > 0m);
        Assert.True(options.SettlementToday > 0m);
        Assert.True(options.TestMode);
        Assert.Contains("interest first", options.AllocationOrder);
        Assert.Contains("including before the due date", options.AllocationOrder);
        Assert.Equal(["InstantEft", "Card"], options.Methods);
        Assert.Equal(ConsumerPaymentRules.NoChargeStatement, options.NoFeeStatement);
    }

    [Fact]
    public async Task A_mock_gateway_cannot_take_a_payment_in_production_but_a_consumer_may_still_pay_when_lending_is_blocked()
    {
        var production = await ArrearsAsync(LendingMode.Production, paymentMock: true);
        production.Loan.IsTest = false;
        await production.Db.SaveChangesAsync();
        var refused = await production.Online.StartAsync(production.Customer.Id, production.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);
        Assert.Equal(409, refused.Status);
        Assert.Empty(production.PaymentGateway.Requests);
        Assert.False((await production.Online.OptionsAsync(production.Customer.Id, production.Loan.Id, default)).Value!.CanPay);

        var blocked = await ArrearsAsync(LendingMode.Blocked, paymentMock: false);
        blocked.Loan.IsTest = false;
        await blocked.Db.SaveChangesAsync();
        var allowed = await blocked.Online.StartAsync(blocked.Customer.Id, blocked.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);
        Assert.True(allowed.Ok, allowed.Error);
        Assert.Equal(OnlinePaymentStatus.Succeeded, allowed.Value!.Status);
        Assert.False(allowed.Value.IsTest);
    }

    [Fact]
    public async Task A_live_gateway_is_refused_for_a_test_loan()
    {
        var h = await ArrearsAsync(LendingMode.Production, paymentMock: false);

        var result = await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("test mode", result.Error);
    }

    [Fact]
    public async Task The_test_outcome_is_honoured_only_by_a_mock_in_test_mode()
    {
        var sandbox = await ArrearsAsync();
        sandbox.PaymentGateway.Status = GatewayStatus.Succeeded;
        await sandbox.Online.StartAsync(sandbox.Customer.Id, sandbox.Loan.Id, 10m, OnlinePaymentMethod.Card, null, "Failed", default);
        Assert.Equal("Failed", sandbox.PaymentGateway.Requests.Single().SimulatedOutcome);

        var production = await ArrearsAsync(LendingMode.Production, paymentMock: false);
        production.Loan.IsTest = false;
        await production.Db.SaveChangesAsync();
        await production.Online.StartAsync(production.Customer.Id, production.Loan.Id, 10m, OnlinePaymentMethod.Card, null, "Failed", default);
        Assert.Null(production.PaymentGateway.Requests.Single().SimulatedOutcome);
    }

    [Fact]
    public async Task The_mock_gateway_can_simulate_a_pending_and_a_failed_payment_and_never_adds_to_the_amount()
    {
        var mock = new MockPaymentGateway();

        var ok = await mock.InitiateAsync(new GatewayPaymentRequest("c", 100m, OnlinePaymentMethod.Card, "LN", null), default);
        var pending = await mock.InitiateAsync(new GatewayPaymentRequest("c", 100m, OnlinePaymentMethod.Card, "LN", "Pending"), default);
        var failed = await mock.InitiateAsync(new GatewayPaymentRequest("c", 100m, OnlinePaymentMethod.Card, "LN", "failed"), default);

        Assert.Equal((GatewayStatus.Succeeded, 100m), (ok.Status, ok.AmountCharged));
        Assert.Equal((GatewayStatus.Pending, 100m), (pending.Status, pending.AmountCharged));
        Assert.Equal((GatewayStatus.Failed, 0m), (failed.Status, failed.AmountCharged));
        Assert.NotEqual(ok.GatewayReference, pending.GatewayReference);
    }

    [Fact]
    public async Task A_closed_loan_does_not_take_payments()
    {
        var h = await ArrearsAsync();
        h.Loan.Status = LoanStatus.Settled;
        await h.Db.SaveChangesAsync();

        Assert.Equal(409, (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 10m, OnlinePaymentMethod.Card, null, null, default)).Status);
        Assert.Equal(409, (await h.Online.PreviewAsync(h.Customer.Id, h.Loan.Id, 10m, default)).Status);
        Assert.False((await h.Online.OptionsAsync(h.Customer.Id, h.Loan.Id, default)).Value!.CanPay);
    }

    [Fact]
    public async Task The_history_lists_online_and_other_payments_with_their_status_including_pending_failed_and_reversed()
    {
        var h = await ArrearsAsync();
        await h.S.Payments.RecordAsync(h.Loan.Id, 30m, TestDb.Today, PaymentMethod.Cash, "branch", default);
        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 40m, OnlinePaymentMethod.Card, null, null, default);
        h.PaymentGateway.Status = GatewayStatus.Failed;
        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 41m, OnlinePaymentMethod.Card, null, null, default);
        h.PaymentGateway.Status = GatewayStatus.Pending;
        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 42m, OnlinePaymentMethod.Card, null, null, default);
        h.PaymentGateway.Status = GatewayStatus.Succeeded;
        var toReverse = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 43m, OnlinePaymentMethod.Card, null, null, default)).Value!;
        await h.Online.HandleCallbackAsync(new GatewayCallback(toReverse.Reference, "Reversed", null, null), default);

        var history = (await h.Online.HistoryAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        Assert.Equal(5, history.Count);
        Assert.Contains(history, r => r.Amount == 30m && r.Kind == "Payment" && r.Status == "Received" && r.Method == "Cash");
        Assert.Contains(history, r => r.Amount == 40m && r.Status == "Succeeded" && r.Interest == 40m);
        Assert.Contains(history, r => r.Amount == 41m && r.Status == "Failed" && r.Interest is null);
        Assert.Contains(history, r => r.Amount == 42m && r.Status == "Pending");
        Assert.Contains(history, r => r.Amount == 43m && r.Status == "Reversed");
        Assert.Equal(1, history.Count(r => r.Amount == 40m));
    }

    [Fact]
    public async Task One_customer_cannot_see_start_or_settle_another_customers_loan()
    {
        var h = await ArrearsAsync();
        var posted = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 40m, OnlinePaymentMethod.Card, null, null, default)).Value!;
        var other = await h.AddOtherCustomerAsync();

        Assert.Equal(404, (await h.Online.OptionsAsync(other.Id, h.Loan.Id, default)).Status);
        Assert.Equal(404, (await h.Online.PreviewAsync(other.Id, h.Loan.Id, 10m, default)).Status);
        Assert.Equal(404, (await h.Online.StartAsync(other.Id, h.Loan.Id, 10m, OnlinePaymentMethod.Card, null, null, default)).Status);
        Assert.Equal(404, (await h.Online.HistoryAsync(other.Id, h.Loan.Id, default)).Status);
        Assert.Equal(404, (await h.Online.GetAsync(other.Id, posted.Id, default)).Status);
        Assert.Equal(404, (await h.Online.SettlementAsync(other.Id, h.Loan.Id, TestDb.Today, default)).Status);
        Assert.Equal(404, (await h.Online.RequestStatementAsync(other.Id, h.Loan.Id, TestDb.Today, default)).Status);
        Assert.Equal(404, (await h.Online.PaySettlementAsync(other.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, null, null, default)).Status);

        var controller = new OnlinePaymentsController(h.Online, new FakeAccess(false, other.Id), Options.Create(new PaymentGatewayOptions())).WithContext();
        Assert.Equal(404, (await controller.Options(h.Loan.Id, default)).Status());
        Assert.Equal(404, (await controller.Preview(h.Loan.Id, new PreviewPaymentRequest(10m), default)).Status());
        Assert.Equal(404, (await controller.Start(h.Loan.Id, new StartPaymentRequest(10m, OnlinePaymentMethod.Card, null, null), default)).Status());
        Assert.Equal(404, (await controller.History(h.Loan.Id, default)).Status());
        Assert.Equal(404, (await controller.Get(posted.Id, default)).Status());
        Assert.Equal(404, (await controller.Settlement(h.Loan.Id, null, default)).Status());
        Assert.Equal(404, (await controller.Statement(h.Loan.Id, new SettlementStatementRequest(TestDb.Today), default)).Status());
        Assert.Equal(404, (await controller.Settle(h.Loan.Id, new SettleRequest(OnlinePaymentMethod.Card, null, null, null), default)).Status());

        var own = new OnlinePaymentsController(h.Online, new FakeAccess(false, h.Customer.Id), Options.Create(new PaymentGatewayOptions())).WithContext();
        Assert.Equal(200, (await own.Options(h.Loan.Id, default) as Microsoft.AspNetCore.Mvc.ObjectResult)!.StatusCode ?? 200);
    }

    [Fact]
    public async Task The_staff_list_shows_payments_that_need_a_look()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Charge = 120m;
        await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.Card, null, null, default);

        Assert.Single(await h.Online.ListForStaffAsync(OnlinePaymentStatus.NeedsReview, default));
        Assert.Empty(await h.Online.ListForStaffAsync(OnlinePaymentStatus.Succeeded, default));
    }

    // ---- The callback endpoint ----

    private static OnlinePaymentsController CallbackController(PayoutHarness h, string secret, string body, string? signature)
    {
        var controller = new OnlinePaymentsController(h.Online, new FakeAccess(false, null), Options.Create(new PaymentGatewayOptions { GatewayCallbackSecret = secret })).WithContext();
        var context = controller.ControllerContext.HttpContext;
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        if (signature is not null) context.Request.Headers["X-Signature"] = signature;
        return controller;
    }

    [Fact]
    public async Task The_callback_endpoint_accepts_only_a_correctly_signed_message()
    {
        var h = await ArrearsAsync();
        h.PaymentGateway.Status = GatewayStatus.Pending;
        var started = (await h.Online.StartAsync(h.Customer.Id, h.Loan.Id, 100m, OnlinePaymentMethod.InstantEft, null, null, default)).Value!;
        var body = JsonSerializer.Serialize(new { reference = started.Reference, status = "Succeeded", amountCharged = 100m });

        Assert.Equal(401, (await CallbackController(h, "shared-secret", body, null).Callback(default)).Status());
        Assert.Equal(401, (await CallbackController(h, "shared-secret", body, "forged").Callback(default)).Status());
        Assert.Equal(401, (await CallbackController(h, "", body, GatewaySignature.Sign("", body)).Callback(default)).Status());
        Assert.Equal(401, (await CallbackController(h, "shared-secret", body + " ", GatewaySignature.Sign("shared-secret", body)).Callback(default)).Status());
        Assert.Empty(h.Db.Payments);

        var ok = await CallbackController(h, "shared-secret", body, GatewaySignature.Sign("shared-secret", body)).Callback(default);
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(ok);
        Assert.Single(h.Db.Payments);

        var repeat = await CallbackController(h, "shared-secret", body, GatewaySignature.Sign("shared-secret", body)).Callback(default);
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(repeat);
        Assert.Single(h.Db.Payments);
    }

    [Fact]
    public async Task The_callback_endpoint_answers_an_unknown_reference_and_bad_json_clearly()
    {
        var h = await ArrearsAsync();
        var unknown = JsonSerializer.Serialize(new { reference = "NOPE", status = "Succeeded" });

        Assert.Equal(404, (await CallbackController(h, "s", unknown, GatewaySignature.Sign("s", unknown)).Callback(default)).Status());
        Assert.NotNull(await CallbackController(h, "s", "not json", GatewaySignature.Sign("s", "not json")).Callback(default));
        var bad = (await CallbackController(h, "s", "not json", GatewaySignature.Sign("s", "not json")).Callback(default)) as Microsoft.AspNetCore.Mvc.ObjectResult;
        Assert.Equal(400, bad!.StatusCode);
    }

    [Fact]
    public void The_callback_is_anonymous_rate_limited_and_the_rest_is_for_applicants()
    {
        var callback = typeof(OnlinePaymentsController).GetMethod(nameof(OnlinePaymentsController.Callback))!;
        Assert.NotEmpty(callback.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false));
        Assert.NotEmpty(callback.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), false));

        foreach (var name in new[] { nameof(OnlinePaymentsController.Start), nameof(OnlinePaymentsController.Preview), nameof(OnlinePaymentsController.Settle), nameof(OnlinePaymentsController.History) })
        {
            var roles = typeof(OnlinePaymentsController).GetMethod(name)!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
                .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles;
            Assert.Equal(Roles.Applicant, roles);
        }
    }
}

public class SettleNowTests
{
    [Fact]
    public async Task The_settlement_for_a_chosen_date_is_itemised_and_says_how_long_a_statement_is_held()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        var date = TestDb.Today.AddDays(10);

        var preview = (await h.Online.SettlementAsync(h.Customer.Id, h.Loan.Id, date, default)).Value!;

        var expected = SettlementCalculator.Calculate(h.Loan.Schedule, date, h.Loan.DisbursementDate);
        Assert.Equal(date, preview.Date);
        Assert.Equal(expected.Value, preview.Total);
        Assert.Equal(expected.Principal, preview.Principal);
        Assert.Equal(expected.Interest, preview.Interest);
        Assert.Equal(expected.Fees, preview.Fees);
        Assert.Equal(preview.Total, preview.Principal + preview.Interest + preview.Fees);
        Assert.Contains("5 business days", preview.Explanation);
        Assert.Contains(date.Year.ToString(), preview.Explanation);
        Assert.Empty(h.Db.SettlementQuotes);
    }

    [Fact]
    public async Task A_settlement_date_in_the_past_or_too_far_ahead_is_refused()
    {
        var h = await PayoutHarness.CreateAsync();

        Assert.Equal(422, (await h.Online.SettlementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today.AddDays(-1), default)).Status);
        Assert.Equal(422, (await h.Online.SettlementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today.AddDays(31), default)).Status);
        Assert.Equal(422, (await h.Online.RequestStatementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today.AddDays(40), default)).Status);
    }

    [Fact]
    public async Task A_settlement_statement_is_delivered_binding_and_held_for_five_business_days_and_asking_again_returns_it()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);

        var statement = (await h.Online.RequestStatementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, default)).Value!;
        var again = (await h.Online.RequestStatementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, default)).Value!;

        Assert.Equal(statement.Id, again.Id);
        Assert.Single(h.Db.SettlementQuotes);
        var quote = await h.Db.SettlementQuotes.SingleAsync();
        Assert.NotNull(quote.DeliveredAt);
        Assert.Equal(await h.S.Days.AddAsync(TestDb.Today, 5, default), quote.ValidUntil);
        Assert.Equal(quote.TotalCents / 100m, statement.Total);
        Assert.True(statement.Payable);
        Assert.Contains("SETTLEMENT STATEMENT", statement.Text);
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == "SettlementQuote");

        var preview = (await h.Online.SettlementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, default)).Value!;
        Assert.Single(preview.Statements);
    }

    [Fact]
    public async Task A_statement_for_a_later_date_is_held_but_cannot_be_paid_before_that_day()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        var date = TestDb.Today.AddDays(7);

        var statement = (await h.Online.RequestStatementAsync(h.Customer.Id, h.Loan.Id, date, default)).Value!;

        Assert.False(statement.Payable);
        Assert.Equal(date, statement.SettlementDate);
        var pay = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, statement.Id, null, null, default);
        Assert.Equal(409, pay.Status);
        Assert.Contains("from that day", pay.Error);
        Assert.Empty(h.PaymentGateway.Requests);
    }

    [Fact]
    public async Task Settling_now_pays_the_itemised_amount_and_closes_the_loan_with_every_follow_up()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        h.Loan.InsurancePremium = 7.5m;
        await h.Db.SaveChangesAsync();
        await h.MakeReadyAsync();
        var options = (await h.Online.OptionsAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        var result = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.InstantEft, null, "settle-1", null, default);

        Assert.True(result.Ok, result.Error);
        var view = result.Value!;
        Assert.Equal(OnlinePaymentStatus.Succeeded, view.Status);
        Assert.Equal(options.SettlementToday, view.Amount);
        Assert.True(view.IsSettlement);
        Assert.True(view.LoanSettled);
        Assert.Equal(options.SettlementToday, h.PaymentGateway.Requests.Single().Amount);
        Assert.Contains("paid up", view.Message);

        var loan = await h.Db.Loans.AsNoTracking().SingleAsync();
        Assert.Equal(LoanStatus.Settled, loan.Status);
        Assert.Equal(TestDb.Today, loan.ClosedOn);
        Assert.Equal(0m, loan.TotalOutstanding);
        Assert.True((await h.Db.Payments.SingleAsync()).IsSettlement);

        var letter = Assert.Single(h.Messages.Sent, m => m.Subject == "Your loan is paid up");
        Assert.Contains("PAID-UP LETTER", letter.Body);
        Assert.Contains(h.Loan.LoanNumber, letter.Body);
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == "PaidUpLetter" && d.DocumentId == loan.Id);
        var document = await h.Db.CustomerDocuments.SingleAsync(d => d.Type == DocumentType.PaidUpLetter);
        Assert.Equal(h.Customer.Id, document.CustomerId);
        Assert.Equal(h.Loan.LoanApplicationId, document.LoanApplicationId);
        Assert.True(document.HasContent);
        Assert.Contains("PAID-UP LETTER", Encoding.UTF8.GetString((await h.Db.CustomerDocumentContents.SingleAsync(c => c.CustomerDocumentId == document.Id)).Content));

        var bureau = await h.Db.BureauEvents.SingleAsync();
        Assert.Equal(BureauEventType.Settled, bureau.Type);
        Assert.Equal(TestDb.Today, bureau.OccurredOn);
        Assert.True(bureau.Immediate);
        Assert.Equal(h.Loan.Id, bureau.LoanId);

        Assert.Equal(TestDb.Today, loan.InsuranceReleasedOn);
        Assert.Contains(await h.Db.AuditLogs.ToListAsync(), a => a.Action == "Loan.InsuranceReleased");
        Assert.Equal(AuthorisationStatus.StoppedByStaff, (await h.Db.PaymentAuthorisations.SingleAsync()).Status);
        Assert.Contains(h.Db.StaffTasks, t => t.Kind == TaskKind.Refund);
    }

    [Fact]
    public async Task A_loan_without_insurance_has_no_insurance_to_release_and_closing_twice_does_nothing_more()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, null, null, default);
        var loan = await h.Db.Loans.SingleAsync();

        await h.Closure.CompleteAsync(loan, default);
        await h.Closure.CompleteAsync(loan, default);

        Assert.Null(loan.InsuranceReleasedOn);
        Assert.Single(h.Db.BureauEvents);
        Assert.Single(h.Messages.Sent, m => m.Subject == "Your loan is paid up");
        Assert.Single(h.Db.CustomerDocuments.Where(d => d.Type == DocumentType.PaidUpLetter));
    }

    [Fact]
    public async Task Closing_does_nothing_for_a_loan_that_is_still_open()
    {
        var h = await PayoutHarness.CreateAsync();

        await h.Closure.CompleteAsync(h.Loan, default);

        Assert.Empty(h.Db.BureauEvents);
        Assert.Empty(h.Db.CustomerDocuments.Where(d => d.Type == DocumentType.PaidUpLetter));
    }

    [Fact]
    public async Task Paying_a_held_statement_settles_the_loan_honours_the_statement_and_uses_the_statement_date()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        var statement = (await h.Online.RequestStatementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, default)).Value!;

        var result = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, statement.Id, null, null, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(statement.Total, result.Value!.Amount);
        Assert.True(result.Value.LoanSettled);
        Assert.Equal(QuoteStatus.Honoured, (await h.Db.SettlementQuotes.SingleAsync()).Status);
        Assert.Equal(statement.SettlementDate, (await h.Db.Payments.SingleAsync()).PaymentDate);
        Assert.Single(h.Db.BureauEvents);
    }

    [Fact]
    public async Task An_expired_stale_or_foreign_statement_cannot_be_paid()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        var statement = (await h.Online.RequestStatementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, default)).Value!;

        // The account moves after the statement: it is stale.
        await h.S.Payments.RecordAsync(h.Loan.Id, 20m, TestDb.Today, PaymentMethod.Cash, "x", default);
        var stale = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, statement.Id, null, null, default);
        Assert.Equal(409, stale.Status);
        Assert.Contains("has changed", stale.Error);

        var quote = await h.Db.SettlementQuotes.SingleAsync();
        quote.ValidUntil = TestDb.Today.AddDays(-1);
        await h.Db.SaveChangesAsync();
        var expired = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, statement.Id, null, null, default);
        Assert.Equal(409, expired.Status);
        Assert.Contains("expired", expired.Error);

        Assert.Equal(404, (await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, 999, null, null, default)).Status);
        Assert.Empty(h.PaymentGateway.Requests);
    }

    [Fact]
    public async Task A_settlement_payment_that_fails_leaves_the_loan_open()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        h.PaymentGateway.Status = GatewayStatus.Failed;

        var result = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, null, null, default);

        Assert.Equal(OnlinePaymentStatus.Failed, result.Value!.Status);
        Assert.False(result.Value.LoanSettled);
        Assert.Equal(LoanStatus.Active, (await h.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(h.Db.BureauEvents);
        Assert.Empty(h.Db.CustomerDocuments.Where(d => d.Type == DocumentType.PaidUpLetter));
    }

    [Fact]
    public async Task A_pending_settlement_closes_the_loan_only_when_the_payment_is_confirmed()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        h.PaymentGateway.Status = GatewayStatus.Pending;
        var started = (await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.InstantEft, null, null, null, default)).Value!;
        Assert.Equal(LoanStatus.Active, (await h.Db.Loans.AsNoTracking().SingleAsync()).Status);

        await h.Online.HandleCallbackAsync(new GatewayCallback(started.Reference, "Succeeded", null, started.Amount), default);

        Assert.Equal(LoanStatus.Settled, (await h.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.Single(h.Db.BureauEvents);
    }

    [Fact]
    public async Task Reversing_the_payment_that_settled_the_loan_reopens_it_and_asks_staff_to_check_what_was_issued()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        var settled = (await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, null, null, default)).Value!;
        Assert.True(settled.LoanSettled);

        var reversed = await h.Online.HandleCallbackAsync(new GatewayCallback(settled.Reference, "Reversed", "Chargeback", null), default);

        Assert.Equal(OnlinePaymentStatus.Reversed, reversed.Value!.Status);
        var loan = await h.Db.Loans.AsNoTracking().SingleAsync();
        Assert.Equal(LoanStatus.Active, loan.Status);
        Assert.Null(loan.ClosedOn);
        Assert.True(loan.TotalOutstanding > 0m);
        Assert.Contains(h.Db.StaffTasks, t => t.Kind == TaskKind.PaymentReview && t.Title.Contains("settled"));
        Assert.Contains(h.Messages.Sent, m => m.Subject == "Your payment was reversed");
    }

    [Fact]
    public async Task Settling_twice_with_the_same_key_charges_once()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);

        var first = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, "k", null, default);
        var second = await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, "k", null, default);

        Assert.Equal(first.Value!.Id, second.Value!.Id);
        Assert.Single(h.PaymentGateway.Requests);
        Assert.Single(h.Db.Payments);
    }

    [Fact]
    public async Task A_loan_that_is_already_paid_up_cannot_be_settled_again()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);
        await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, null, null, default);

        Assert.Equal(409, (await h.Online.PaySettlementAsync(h.Customer.Id, h.Loan.Id, OnlinePaymentMethod.Card, null, null, null, default)).Status);
        Assert.Equal(409, (await h.Online.SettlementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, default)).Status);
    }

    [Fact]
    public async Task The_existing_settlement_quote_service_still_quotes_for_today_by_default()
    {
        var h = await PayoutHarness.CreateAsync(monthsAgo: 2);

        var quote = await h.S.Statements.QuoteSettlementAsync(h.Loan.Id, default);

        Assert.Equal(TestDb.Today, quote.Value!.SettlementDate);
        Assert.Equal(422, (await h.S.Statements.QuoteSettlementAsync(h.Loan.Id, default, TestDb.Today.AddDays(-1))).Status);
    }
}
