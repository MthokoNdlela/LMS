using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class PortalSummaryTests
{
    [Fact]
    public async Task The_summary_shows_the_amount_borrowed_balance_next_instalment_and_settlement_as_at_today()
    {
        var h = await PortalHarness.CreateAsync();
        var loan = h.Loan;

        var summary = (await h.Portal.LoanAsync(h.Customer.Id, loan.Id, default)).Value!;

        Assert.Equal(loan.LoanNumber, summary.LoanNumber);
        Assert.Equal(2000m, summary.Principal);
        Assert.Equal(loan.Schedule.Sum(r => r.InterestDue), summary.TotalInterest);
        Assert.Equal(loan.Schedule.Sum(r => r.FeesDue), summary.TotalFees);
        Assert.Equal(0m, summary.TotalInsurance);
        Assert.Equal(loan.Schedule.Sum(r => r.TotalDue), summary.TotalRepayable);
        Assert.Equal(loan.TotalOutstanding, summary.Balance);
        Assert.Equal(0m, summary.Arrears);
        Assert.Null(summary.ArrearsMessage);
        Assert.Equal(h.Row(1).DueDate, summary.NextDueDate);
        Assert.Equal(h.Row(1).Outstanding, summary.NextInstalment);
        Assert.Equal(SettlementCalculator.Calculate(loan.Schedule, TestDb.Today, loan.DisbursementDate).Value, summary.SettlementToday);
        Assert.True(summary.CanPay);
        Assert.Equal(3, summary.TermMonths);
        Assert.False(summary.HasDebitOrder);
    }

    [Fact]
    public void Insurance_is_shown_separately_from_the_other_fees()
    {
        var loan = new Loan
        {
            LoanNumber = "LN-1", PrincipalAmount = 1000m, InsurancePremium = 10m, Status = LoanStatus.Active, DisbursementDate = new DateOnly(2026, 1, 1),
            Schedule = Enumerable.Range(1, 3).Select(n => new RepaymentSchedule
            {
                InstallmentNumber = n, DueDate = new DateOnly(2026, 1, 1).AddMonths(n), PrincipalDue = 300m, InterestDue = 20m, FeesDue = 25m
            }).ToList()
        };

        var summary = PortalService.Summarise(loan, true, new DateOnly(2026, 1, 15));

        Assert.Equal(30m, summary.TotalInsurance);
        Assert.Equal(45m, summary.TotalFees);
        Assert.Equal(60m, summary.TotalInterest);
        Assert.True(summary.HasDebitOrder);
    }

    [Fact]
    public async Task Arrears_are_shown_in_plain_language_with_the_days_and_no_threat()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 2);

        var summary = (await h.Portal.LoanAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        Assert.True(summary.Arrears > 0m);
        Assert.True(summary.DaysInArrears > 0);
        Assert.Contains("behind on your payments", summary.ArrearsMessage);
        Assert.Contains("no extra cost", summary.ArrearsMessage);
        Assert.Empty(MessageSafeguards.Scan(summary.ArrearsMessage));
    }

    [Fact]
    public async Task A_closed_loan_has_no_balance_arrears_or_next_instalment()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 2);
        h.Loan.Status = LoanStatus.Settled;
        await h.Db.SaveChangesAsync();

        var summary = (await h.Portal.LoanAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        Assert.Equal(0m, summary.Balance);
        Assert.Equal(0m, summary.Arrears);
        Assert.Null(summary.NextDueDate);
        Assert.False(summary.CanPay);
    }

    [Fact]
    public async Task The_schedule_lists_every_instalment_with_what_is_paid_and_what_is_overdue()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 2);

        var rows = (await h.Portal.ScheduleAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        Assert.Equal(3, rows.Count);
        Assert.Equal([1, 2, 3], rows.Select(r => r.Number));
        Assert.True(rows[0].Overdue);
        Assert.Equal("Not paid yet", rows[0].Status);
        Assert.Equal(h.Row(1).TotalDue, rows[0].TotalDue);
        Assert.False(rows[2].Overdue);
    }

    [Fact]
    public async Task Payment_history_shows_how_each_payment_was_applied_interest_then_fees_then_principal()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 2);
        Assert.True((await h.S.Payments.RecordAsync(h.Loan.Id, 50m, TestDb.Today, PaymentMethod.Eft, "pay-1", default)).Ok);

        var rows = (await h.Portal.PaymentsAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        var row = Assert.Single(rows);
        Assert.Equal(50m, row.Amount);
        Assert.Equal(50m, row.Interest);
        Assert.Equal(0m, row.Fees);
        Assert.Equal(0m, row.Principal);
        Assert.Equal("Received", row.Status);
    }
}

public class PortalDocumentTests
{
    private static async Task<PortalHarness> WithDocumentsAsync()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 3);
        var start = h.Loan.DisbursementDate;
        Assert.True((await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Ok);
        Assert.True((await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, null, default)).Ok);
        Assert.True((await h.Requests.SettlementAsync(h.Customer.Id, h.Loan.Id, null, default)).Ok);
        await h.Collections.DetectDefaultsAsync(TestDb.Today, default);
        await h.Collections.SetNoticePreferenceAsync(h.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        Assert.True((await h.Collections.CreateNoticeAsync(h.Loan.Id, default)).Ok);
        return h;
    }

    [Fact]
    public async Task The_library_gathers_the_quotation_agreement_statements_notices_and_settlement_statements()
    {
        var h = await WithDocumentsAsync();

        var items = await h.Portal.DocumentsAsync(h.Customer.Id, default);

        Assert.Contains(items, i => i.Category == "Pre-agreement statement and quotation");
        Assert.Contains(items, i => i.Category == "Credit agreement");
        Assert.Contains(items, i => i.Category == "Statement of account (Form 26)" && i.LoanNumber == h.Loan.LoanNumber);
        Assert.Contains(items, i => i.Category == "Balance statement");
        Assert.Contains(items, i => i.Category == "Settlement statement");
        Assert.Contains(items, i => i.Category == "Notice (courtesy copy)");
        Assert.Equal(items.Count, items.Select(i => i.Key).Distinct().Count());
    }

    [Fact]
    public async Task A_default_notice_in_the_library_is_marked_as_a_courtesy_copy()
    {
        var h = await WithDocumentsAsync();

        var notice = (await h.Portal.DocumentsAsync(h.Customer.Id, default)).Single(i => i.Key.StartsWith("notice-"));
        var file = (await h.Portal.DownloadAsync(h.Customer.Id, notice.Key, default)).Value!;

        Assert.True(notice.IsCourtesyCopy);
        Assert.Contains("courtesy copy", notice.Note);
        var html = Encoding.UTF8.GetString(file.Content);
        Assert.Contains("COURTESY COPY", html);
        Assert.Contains("registered mail", html);
    }

    [Fact]
    public async Task A_download_is_a_free_print_friendly_web_page_and_is_audited()
    {
        var h = await WithDocumentsAsync();
        var statement = (await h.Portal.DocumentsAsync(h.Customer.Id, default)).First(i => i.Key.StartsWith("statement-"));

        var result = await h.Portal.DownloadAsync(h.Customer.Id, statement.Key, default);

        Assert.True(result.Ok, result.Error);
        Assert.StartsWith("text/html", result.Value!.ContentType);
        Assert.EndsWith(".html", result.Value.FileName);
        var html = Encoding.UTF8.GetString(result.Value.Content);
        Assert.Contains("FORM 26", html);
        Assert.Contains("not a PDF", html);
        Assert.Contains("free of charge", html);
        Assert.Contains("SHA-256", html);
        Assert.Contains("not PDF", PortalService.FormatNote);
        var id = int.Parse(statement.Key.Split('-')[1]);
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "LibraryDocument.Viewed" && a.EntityId == id && a.Reason!.Contains("free of charge"));
    }

    [Fact]
    public async Task Every_download_is_logged_even_when_the_same_document_is_fetched_again()
    {
        var h = await WithDocumentsAsync();
        var key = (await h.Portal.DocumentsAsync(h.Customer.Id, default)).First(i => i.Key.StartsWith("agreement-")).Key;

        await h.Portal.DownloadAsync(h.Customer.Id, key, default);
        await h.Portal.DownloadAsync(h.Customer.Id, key, default);

        Assert.Equal(2, h.Db.AuditLogs.Count(a => a.Action == "LibraryDocument.Viewed"));
    }

    [Fact]
    public void The_print_page_escapes_the_document_text()
    {
        var doc = new LibraryDocument("statement-1", "Statement", "A & B <title>", "REF-1", DateTime.UtcNow, null, "Statement", 1, null, "<script>alert(1)</script>", "HASH", false);

        var html = PortalService.PrintPage(doc);

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("A &amp; B &lt;title&gt;", html);
    }

    [Fact]
    public async Task Another_consumer_cannot_see_or_download_any_of_the_documents()
    {
        var h = await WithDocumentsAsync();
        var other = await h.OtherAsync();
        var keys = (await h.Portal.DocumentsAsync(h.Customer.Id, default)).Select(i => i.Key).ToList();

        Assert.Empty(await h.Portal.DocumentsAsync(other.Id, default));
        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            Assert.Equal(404, (await h.Portal.DownloadAsync(other.Id, key, default)).Status);
            Assert.Equal(404, (await h.Requests.CopyAsync(other.Id, key, default)).Status);
        }
        Assert.Equal(404, (await h.Portal.DownloadAsync(h.Customer.Id, "statement-9999", default)).Status);
        Assert.Equal(404, (await h.Portal.DownloadAsync(h.Customer.Id, "nonsense", default)).Status);
    }

    [Fact]
    public async Task Messages_sent_to_the_consumer_such_as_the_paid_up_letter_and_payment_notices_are_in_the_library()
    {
        var h = await PortalHarness.CreateAsync();
        await h.Delivery.SendAsync(h.Customer, null, "PaidUpLetter", h.Loan.Id, "h", "Your loan is paid up", "You have paid in full.", false, default);
        await h.Db.SaveChangesAsync();

        var items = await h.Portal.DocumentsAsync(h.Customer.Id, default);

        var letter = Assert.Single(items, i => i.Category == "Paid-up letter");
        Assert.Contains("You have paid in full", Encoding.UTF8.GetString((await h.Portal.DownloadAsync(h.Customer.Id, letter.Key, default)).Value!.Content));
    }
}

public class PortalRequestTests
{
    private static async Task<int> ConfirmationsAsync(PortalHarness h) =>
        await h.Db.DeliveryRecords.CountAsync(d => d.DocumentType == "RequestConfirmation");

    [Fact]
    public async Task A_balance_request_starts_the_ten_business_day_timer_and_is_confirmed_in_writing()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var businessDays = await h.S.Parameters.GetIntAsync(ParameterKeys.BalanceStatementBusinessDaysShort, TestDb.Today, default);

        var result = await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, null, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("BalanceStatement", result.Value!.Kind);
        Assert.Equal(await h.S.Days.AddAsync(TestDb.Today, businessDays, default), result.Value.DueOn);
        Assert.True(result.Value.ConfirmationSent);
        var request = await h.Db.BalanceRequests.SingleAsync();
        Assert.Equal(RequestChannel.Website, request.Channel);
        Assert.Equal(BalanceRequestStatus.Delivered, request.Status);
        Assert.Equal(1, await ConfirmationsAsync(h));
        var confirmation = await h.Db.InboxMessages.SingleAsync(m => m.Kind == InboxKind.Confirmation);
        Assert.Contains($"BR-{request.Id:D6}", confirmation.Body);
        Assert.Contains("It costs you nothing", confirmation.Body);
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "BalanceRequest.Received");
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "PortalRequest.Confirmed");
    }

    [Fact]
    public async Task A_second_balance_request_inside_the_repeat_period_is_not_needed_and_says_so()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, null, default);

        var again = await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, null, default);

        Assert.Equal("Not needed", again.Value!.Status);
        Assert.False(again.Value.ConfirmationSent);
        Assert.Equal(1, await ConfirmationsAsync(h));
    }

    [Fact]
    public async Task A_balance_period_that_ends_before_it_starts_or_in_the_future_is_refused()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);

        Assert.Equal(422, (await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, TestDb.Today, TestDb.Today.AddDays(-5), default)).Status);
        Assert.Equal(422, (await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, TestDb.Today.AddDays(5), default)).Status);
        Assert.Empty(h.Db.BalanceRequests);
    }

    [Fact]
    public async Task A_settlement_request_issues_a_held_statement_with_its_timer_and_confirmation()
    {
        var h = await PortalHarness.CreateAsync();
        var validity = await h.S.Parameters.GetIntAsync(ParameterKeys.SettlementValidityBusinessDays, TestDb.Today, default);

        var result = await h.Requests.SettlementAsync(h.Customer.Id, h.Loan.Id, null, default);

        Assert.True(result.Ok, result.Error);
        var quote = await h.Db.SettlementQuotes.SingleAsync();
        Assert.NotNull(quote.DeliveredAt);
        Assert.Equal(await h.S.Days.AddAsync(TestDb.Today, validity, default), quote.ValidUntil);
        Assert.Equal(quote.DueBy, result.Value!.DueOn);
        Assert.Equal(quote.QuoteNumber, result.Value.Reference);
        Assert.Contains($"R{Money.Rand(quote.TotalCents)}", result.Value.Message);
        Assert.Equal(1, await ConfirmationsAsync(h));
        Assert.Equal(404, (await h.Requests.SettlementAsync(h.Customer.Id, 9999, null, default)).Status);
        Assert.Equal(422, (await h.Requests.SettlementAsync(h.Customer.Id, h.Loan.Id, TestDb.Today.AddDays(40), default)).Status);
    }

    [Fact]
    public async Task A_dispute_starts_the_answer_timer_sets_the_rights_flag_and_is_confirmed()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        await h.S.Ledger.SyncAsync(h.Loan, TestDb.Today, default);
        await h.Db.SaveChangesAsync();
        var entry = (await h.S.Ledger.EntriesAsync(h.Loan.Id, default)).First();
        var days = await h.S.Parameters.GetIntAsync(ParameterKeys.DisputeResponseBusinessDays, TestDb.Today, default);

        var result = await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, "This interest charge is wrong", [entry.Id], 25m, default);

        Assert.True(result.Ok, result.Error);
        var dispute = await h.Db.Disputes.SingleAsync();
        Assert.Equal(RequestChannel.Website, dispute.Channel);
        Assert.Equal(await h.S.Days.AddAsync(TestDb.Today, days, default), dispute.ResponseDue);
        Assert.Equal(dispute.ResponseDue, result.Value!.DueOn);
        Assert.Equal(25m, dispute.DisputedAmount);
        Assert.True(dispute.BlocksEnforcement);
        Assert.Contains(h.Db.RightsFlags, f => f.CustomerId == h.Customer.Id && f.SourceType == "Dispute");
        Assert.Equal(1, await ConfirmationsAsync(h));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Dispute.Opened");
    }

    [Fact]
    public async Task A_dispute_needs_reasons_and_only_entries_that_are_on_the_consumers_own_account()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);

        Assert.Equal(422, (await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, " ", null, 0m, default)).Status);
        Assert.Equal(422, (await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, "Wrong entry", [987654], 0m, default)).Status);
        Assert.Equal(422, (await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, "Wrong entry", null, -1m, default)).Status);
        Assert.Empty(h.Db.Disputes);
    }

    [Fact]
    public async Task A_reasons_request_goes_through_the_existing_reasons_flow()
    {
        var h = await PortalHarness.CreateAsync();
        h.S.H.Application.Status = ApplicationStatus.Declined;
        await h.Db.SaveChangesAsync();

        var result = await h.Requests.ReasonsAsync(h.Customer.Id, h.S.H.Application.Id, default);

        Assert.True(result.Ok, result.Error);
        var request = await h.Db.ReasonRequests.SingleAsync();
        Assert.Equal("Website", request.RequestedVia);
        Assert.Equal(request.DueOn, result.Value!.DueOn);
        Assert.Equal(ReasonRequestStatus.Delivered, request.Status);
        Assert.Contains(h.Db.InboxMessages, m => m.DocumentType == "ReasonLetter");
        Assert.True((await h.Requests.ReasonsAsync(h.Customer.Id, h.S.H.Application.Id, default)).Error!.Contains("already"));
    }

    [Fact]
    public async Task A_reasons_request_for_an_application_that_was_not_declined_is_refused()
    {
        var h = await PortalHarness.CreateAsync();

        var result = await h.Requests.ReasonsAsync(h.Customer.Id, h.S.H.Application.Id, default);

        Assert.False(result.Ok);
        Assert.Empty(h.Db.ReasonRequests);
    }

    [Fact]
    public async Task One_free_replacement_copy_of_a_statement_a_year_and_the_second_is_refused()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var start = h.Loan.DisbursementDate;
        var statement = (await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Value!;
        var key = $"statement-{statement.Id}";

        var first = await h.Requests.CopyAsync(h.Customer.Id, key, default);
        var second = await h.Requests.CopyAsync(h.Customer.Id, key, default);

        Assert.True(first.Ok, first.Error);
        Assert.False(second.Ok);
        Assert.Equal(409, second.Status);
        Assert.Contains("free replacement copy", second.Error);
        var copy = await h.Db.DeliveryRecords.SingleAsync(d => d.IsReplacementCopy && d.DocumentType == "Statement");
        Assert.Equal(statement.Id, copy.DocumentId);
        Assert.Equal(statement.Hash, copy.DocumentHash);
        Assert.Equal(2, await h.Db.InboxMessages.CountAsync(m => m.DocumentType == "Statement" && m.DocumentId == statement.Id));
    }

    [Fact]
    public async Task A_replacement_copy_of_one_document_does_not_use_up_the_free_copy_of_another()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 2);
        var start = h.Loan.DisbursementDate;
        var one = (await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Value!;
        var two = (await h.Statements.GenerateAsync(h.Loan.Id, start.AddMonths(1), start.AddMonths(2).AddDays(-1), false, default)).Value!;

        Assert.True((await h.Requests.CopyAsync(h.Customer.Id, $"statement-{one.Id}", default)).Ok);
        Assert.True((await h.Requests.CopyAsync(h.Customer.Id, $"statement-{two.Id}", default)).Ok);
        Assert.False((await h.Requests.CopyAsync(h.Customer.Id, $"statement-{one.Id}", default)).Ok);
    }

    [Fact]
    public async Task The_free_copy_comes_back_after_a_year()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var start = h.Loan.DisbursementDate;
        var statement = (await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Value!;
        var key = $"statement-{statement.Id}";
        Assert.True((await h.Requests.CopyAsync(h.Customer.Id, key, default)).Ok);

        foreach (var record in await h.Db.DeliveryRecords.Where(d => d.IsReplacementCopy).ToListAsync()) record.SentAt = DateTime.UtcNow.AddDays(-400);
        await h.Db.SaveChangesAsync();

        Assert.True((await h.Requests.CopyAsync(h.Customer.Id, key, default)).Ok);
    }

    [Fact]
    public async Task The_agreement_copy_uses_the_existing_one_free_copy_rule()
    {
        var h = await PortalHarness.CreateAsync();
        var key = (await h.Portal.DocumentsAsync(h.Customer.Id, default)).Single(i => i.Key.StartsWith("agreement-")).Key;

        var first = await h.Requests.CopyAsync(h.Customer.Id, key, default);
        var second = await h.Requests.CopyAsync(h.Customer.Id, key, default);

        Assert.True(first.Ok, first.Error);
        Assert.False(second.Ok);
        Assert.Equal(1, await h.Db.DeliveryRecords.CountAsync(d => d.IsReplacementCopy && d.DocumentType == Delivery.AgreementCopy));
    }

    [Fact]
    public async Task Changing_how_documents_are_sent_needs_a_security_code_and_the_confirmation_uses_the_new_choice()
    {
        var h = await PortalHarness.CreateAsync();

        var refused = await h.Requests.PreferenceAsync(h.Customer.Id, h.User.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Sms", null, null, null, null, null, null), default);
        Assert.Equal(403, refused.Status);
        Assert.Equal(DeliveryChannel.Email, h.Customer.PreferredDelivery);

        var token = await h.P.StepUpAsync();
        var result = await h.Requests.PreferenceAsync(h.Customer.Id, h.User.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Sms", null, null, null, null, null, token), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("DeliveryPreference", result.Value!.Kind);
        Assert.Equal(DeliveryChannel.Sms, h.Customer.PreferredDelivery);
        Assert.Equal(DeliveryChannel.Sms, h.Sender.Sent.Last().Channel);
        Assert.Contains("We have received your request", h.Sender.Sent.Last().Body);
        var confirmation = await h.Db.InboxMessages.SingleAsync(m => m.Kind == InboxKind.Confirmation);
        Assert.Equal(DeliveryChannel.Sms, confirmation.Channel);

        var reused = await h.Requests.PreferenceAsync(h.Customer.Id, h.User.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Post", null, null, null, null, null, token), default);
        Assert.Equal(403, reused.Status);
    }

    [Fact]
    public async Task A_change_of_address_for_notices_needs_a_security_code_and_adds_a_new_address_for_notices()
    {
        var h = await PortalHarness.CreateAsync();
        var token = await h.P.StepUpAsync();

        var result = await h.Requests.PreferenceAsync(h.Customer.Id, h.User.Id, new PreferenceInput(PreferenceKind.NoticeAddress, null, "9 Oak Lane", null, "Pretoria", "0001", null, token), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("Address", result.Value!.Kind);
        Assert.Equal("9 Oak Lane", h.Customer.AddressLine1);
        Assert.Contains("9 Oak Lane", (await h.Delivery.CurrentNoticeAddressAsync(h.Customer.Id, default))!.Address);
        Assert.Equal(1, await ConfirmationsAsync(h));
    }

    [Fact]
    public async Task Only_the_address_and_delivery_choices_can_be_changed_from_the_requests_page()
    {
        var h = await PortalHarness.CreateAsync();

        var result = await h.Requests.PreferenceAsync(h.Customer.Id, h.User.Id, new PreferenceInput(PreferenceKind.Language, "en", null, null, null, null, null, null), default);

        Assert.Equal(422, result.Status);
    }

    [Fact]
    public async Task Marketing_choices_are_saved_with_the_wording_version_and_confirmed()
    {
        var h = await PortalHarness.CreateAsync();

        var result = await h.Requests.MarketingAsync(h.Customer.Id, true, false, true, false, default);

        Assert.True(result.Ok, result.Error);
        var pref = await h.Db.MarketingPreferences.SingleAsync();
        Assert.True(pref.OptOutTelemarketing);
        Assert.False(pref.OptOutListSharing);
        Assert.True(pref.OptOutMassMessages);
        Assert.Equal("Website", pref.Channel);
        Assert.False(string.IsNullOrEmpty(pref.TextVersion));
        Assert.Equal(1, await ConfirmationsAsync(h));
    }

    [Fact]
    public async Task A_debit_order_can_be_cancelled_by_the_consumer_and_a_second_cancel_is_refused()
    {
        var h = await PortalHarness.CreateAsync();
        await h.P.MakeReadyAsync();
        var active = await h.Db.PaymentAuthorisations.SingleAsync(a => a.Status == AuthorisationStatus.Active);

        var result = await h.Requests.CancelDebitOrderAsync(h.Customer.Id, h.Loan.Id, "I moved banks", default);

        Assert.True(result.Ok, result.Error);
        var ended = await h.Db.PaymentAuthorisations.SingleAsync(a => a.Id == active.Id);
        Assert.Equal(AuthorisationStatus.CancelledByConsumer, ended.Status);
        Assert.Contains("I moved banks", ended.EndedReason);
        Assert.Equal(1, await ConfirmationsAsync(h));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "DebitOrder.Ended");
        Assert.Equal(409, (await h.Requests.CancelDebitOrderAsync(h.Customer.Id, h.Loan.Id, null, default)).Status);
    }

    [Fact]
    public async Task Changing_a_debit_order_needs_a_security_code_the_wording_and_ends_the_old_authority()
    {
        var h = await PortalHarness.CreateAsync();
        await h.P.MakeReadyAsync();
        var old = await h.Db.PaymentAuthorisations.SingleAsync(a => a.Status == AuthorisationStatus.Active);
        var screen = (await h.Requests.DebitOrderAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        var noCode = await h.Requests.ChangeDebitOrderAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, screen.WordingVersion, null, default);
        var notAgreed = await h.Requests.ChangeDebitOrderAsync(h.Customer.Id, h.User.Id, h.Loan.Id, false, screen.WordingVersion, await h.P.StepUpAsync(), default);
        Assert.Equal(403, noCode.Status);
        Assert.Equal(422, notAgreed.Status);
        Assert.Equal(AuthorisationStatus.Active, (await h.Db.PaymentAuthorisations.SingleAsync(a => a.Id == old.Id)).Status);

        var changed = await h.Requests.ChangeDebitOrderAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, screen.WordingVersion, await h.P.StepUpAsync(), default);

        Assert.True(changed.Ok, changed.Error);
        Assert.Equal(AuthorisationStatus.CancelledByConsumer, (await h.Db.PaymentAuthorisations.SingleAsync(a => a.Id == old.Id)).Status);
        var current = await h.Db.PaymentAuthorisations.SingleAsync(a => a.Status == AuthorisationStatus.Active);
        Assert.NotEqual(old.Id, current.Id);
        Assert.Equal("DebitOrderChange", changed.Value!.Kind);
        Assert.Equal(1, await ConfirmationsAsync(h));
    }

    [Fact]
    public async Task A_debt_review_notice_opens_the_review_pauses_collection_and_starts_the_decision_timer()
    {
        var h = await PortalHarness.CreateAsync();
        var applied = TestDb.Today.AddDays(-2);

        var result = await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor Dube", "011 555 0000", applied, default);

        Assert.True(result.Ok, result.Error);
        var review = await h.Db.DebtReviewCases.SingleAsync();
        var businessDays = await h.S.Parameters.GetIntAsync(ParameterKeys.DebtReviewTerminationBusinessDays, TestDb.Today, default);
        Assert.Equal(await h.S.Days.AddAsync(applied, businessDays, default), review.TerminationDecisionDue);
        Assert.Equal(h.Customer.Id, review.CustomerId);
        Assert.Equal(LoanStatus.UnderDebtReview, (await h.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(DebtReviewSource.CustomerDeclaration, h.Customer.DebtReviewSource);
        Assert.Equal(DebtReviewStatus.UnderReview, h.Customer.DebtReviewStatus);
        Assert.Contains(h.Db.StaffTasks, t => t.Kind == TaskKind.Other && t.Title.Contains("Counsellor Dube"));
        Assert.Contains(h.Db.StaffTasks, t => t.Kind == TaskKind.DebtReviewTerminationDecision);
        Assert.Equal(1, await ConfirmationsAsync(h));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "DebtReview.DeclaredByConsumer");
    }

    [Fact]
    public async Task After_a_debt_review_notice_the_reminders_stop()
    {
        var h = await PortalHarness.CreateAsync();
        await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor Dube", null, null, default);

        var run = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);

        Assert.Equal(0, run.Sent);
        Assert.Equal(1, run.Suppressed);
    }

    [Fact]
    public async Task A_debt_review_notice_needs_a_counsellor_a_sensible_date_and_is_not_taken_twice()
    {
        var h = await PortalHarness.CreateAsync();

        Assert.Equal(422, (await h.Requests.DebtReviewAsync(h.Customer.Id, " ", null, null, default)).Status);
        Assert.Equal(422, (await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor", null, TestDb.Today.AddDays(3), default)).Status);
        Assert.Equal(422, (await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor", null, new DateOnly(1999, 1, 1), default)).Status);
        Assert.Empty(h.Db.DebtReviewCases);

        Assert.True((await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor", null, null, default)).Ok);
        Assert.Equal(409, (await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor", null, null, default)).Status);
        Assert.Single(h.Db.DebtReviewCases);
    }

    [Fact]
    public async Task A_complaint_starts_the_answer_timer_and_is_confirmed()
    {
        var h = await PortalHarness.CreateAsync();
        var days = await h.S.Parameters.GetIntAsync(ParameterKeys.ComplaintResponseBusinessDays, TestDb.Today, default);

        var result = await h.Requests.ComplaintAsync(h.Customer.Id, h.Loan.Id, "fees and charges", "I was charged twice for the service fee", default);

        Assert.True(result.Ok, result.Error);
        var complaint = await h.Db.Complaints.SingleAsync();
        Assert.Equal("Fees and charges", complaint.Category);
        Assert.Equal("Website", complaint.Channel);
        Assert.Equal(await h.S.Days.AddAsync(TestDb.Today, days, default), complaint.ResponseDue);
        Assert.Equal(complaint.ResponseDue, result.Value!.DueOn);
        Assert.Equal(complaint.Reference, result.Value.Reference);
        Assert.Contains(h.Loan.Id.ToString(), complaint.LoanIdsJson);
        Assert.Equal(1, await ConfirmationsAsync(h));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Complaint.Opened");
    }

    [Fact]
    public async Task A_complaint_with_an_unknown_category_is_filed_as_something_else_and_needs_a_description()
    {
        var h = await PortalHarness.CreateAsync();

        Assert.Equal(422, (await h.Requests.ComplaintAsync(h.Customer.Id, null, "Service", "", default)).Status);
        Assert.True((await h.Requests.ComplaintAsync(h.Customer.Id, null, "made up", "The branch was rude to me", default)).Ok);
        Assert.Equal("Something else", (await h.Db.Complaints.SingleAsync()).Category);
        Assert.Equal(404, (await h.Requests.ComplaintAsync(h.Customer.Id, 9999, "Service", "About a loan that is not mine", default)).Status);
    }

    [Fact]
    public async Task A_restructure_request_is_only_a_request_to_a_credit_officer_and_changes_nothing()
    {
        var h = await PortalHarness.CreateAsync();
        var before = Snapshot(h.Loan);

        var result = await h.Requests.RestructureAsync(h.Customer.Id, h.Loan.Id, ChangeSubject.ExtendTerm, "I lost hours at work and need longer to repay", default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("Restructure", result.Value!.Kind);
        var change = await h.Db.ChangeRequests.SingleAsync();
        Assert.StartsWith(PortalRequestRules.RestructurePrefix, change.Description);
        Assert.Equal(before, Snapshot(await h.Db.Loans.AsNoTracking().Include(l => l.Schedule).SingleAsync()));
        Assert.Empty(h.Db.LoanTermVersions);
        Assert.Equal(1, await ConfirmationsAsync(h));
        Assert.Contains("does not change unless we both agree in writing", result.Value.Message);
    }

    [Theory]
    [InlineData(ChangeSubject.InterestRate)]
    [InlineData(ChangeSubject.ServiceFee)]
    [InlineData(ChangeSubject.FeeMethod)]
    public async Task A_change_to_the_rate_or_the_fees_cannot_be_asked_for_from_the_dashboard(ChangeSubject subject)
    {
        var h = await PortalHarness.CreateAsync();

        var result = await h.Requests.RestructureAsync(h.Customer.Id, h.Loan.Id, subject, "Please lower it", default);

        Assert.Equal(422, result.Status);
        Assert.Empty(h.Db.ChangeRequests);
    }

    private static string Snapshot(Loan loan) =>
        $"{loan.PrincipalAmount}|{loan.MonthlyInterestRatePercent}|{loan.AnnualInterestRate}|{loan.InitiationFee}|{loan.MonthlyServiceFee}|{loan.InsurancePremium}|{loan.TermMonths}|{loan.MonthlyInstallment}|" +
        $"{loan.TotalOutstanding}|{string.Join(",", loan.Schedule.OrderBy(r => r.InstallmentNumber).Select(r => $"{r.DueDate}:{r.PrincipalDue}:{r.InterestDue}:{r.FeesDue}"))}";

    [Fact]
    public async Task No_request_the_dashboard_offers_changes_the_rate_fees_term_or_amount_borrowed()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var before = Snapshot(h.Loan);
        var start = h.Loan.DisbursementDate;
        var statement = (await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Value!;

        await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, null, default);
        await h.Requests.SettlementAsync(h.Customer.Id, h.Loan.Id, null, default);
        await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, "This entry is wrong", null, 10m, default);
        await h.Requests.ComplaintAsync(h.Customer.Id, h.Loan.Id, "Fees and charges", "The fees are too high for me", default);
        await h.Requests.RestructureAsync(h.Customer.Id, h.Loan.Id, ChangeSubject.ShortenTerm, "I want to finish sooner", default);
        await h.Requests.RestructureAsync(h.Customer.Id, h.Loan.Id, ChangeSubject.ReduceInstalment, "I want to pay less each month", default);
        await h.Requests.MarketingAsync(h.Customer.Id, true, true, true, true, default);
        await h.Requests.CopyAsync(h.Customer.Id, $"statement-{statement.Id}", default);

        Assert.Equal(before, Snapshot(await h.Db.Loans.AsNoTracking().Include(l => l.Schedule).SingleAsync()));
        Assert.Empty(h.Db.LoanTermVersions);
    }

    [Fact]
    public void The_portal_controller_offers_no_write_that_could_carry_a_rate_fee_term_or_principal()
    {
        var methods = typeof(PortalController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).ToList();

        Assert.DoesNotContain(methods, m => m.GetCustomAttributes().Any(a => a is HttpPutAttribute or HttpPatchAttribute or HttpDeleteAttribute));
        var names = typeof(PortalController).Assembly.GetTypes().Where(t => t.Namespace == "LoanManagement.Api.Controllers" && t.Name.StartsWith("Portal") && t.Name.EndsWith("Request"))
            .SelectMany(t => t.GetProperties().Select(p => p.Name)).ToList();
        Assert.NotEmpty(names);
        Assert.DoesNotContain(names, n => Regex.IsMatch(n, "rate|fee|term|principal|instal|premium", RegexOptions.IgnoreCase));
        var blockedSubjects = new[] { ChangeSubject.InterestRate, ChangeSubject.ServiceFee, ChangeSubject.FeeMethod };
        Assert.DoesNotContain(PortalRequestRules.RestructureSubjects, s => blockedSubjects.Contains(s));
    }

    [Fact]
    public async Task The_requests_page_lists_every_kind_of_request_with_status_and_due_date_and_only_the_consumers_own()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var start = h.Loan.DisbursementDate;
        var statement = (await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Value!;
        await h.Requests.BalanceAsync(h.Customer.Id, h.Loan.Id, null, null, default);
        await h.Requests.SettlementAsync(h.Customer.Id, h.Loan.Id, null, default);
        await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, "This entry is wrong", null, 10m, default);
        await h.Requests.ComplaintAsync(h.Customer.Id, h.Loan.Id, "Service", "Nobody answered my call", default);
        await h.Requests.MarketingAsync(h.Customer.Id, true, false, false, false, default);
        await h.Requests.RestructureAsync(h.Customer.Id, h.Loan.Id, ChangeSubject.ExtendTerm, "I need more time to pay", default);
        await h.Requests.CopyAsync(h.Customer.Id, $"statement-{statement.Id}", default);
        await h.Requests.DebtReviewAsync(h.Customer.Id, "Counsellor Dube", null, null, default);
        await h.Requests.PreferenceAsync(h.Customer.Id, h.User.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Sms", null, null, null, null, null, await h.P.StepUpAsync()), default);

        var list = await h.Requests.RequestsAsync(h.Customer.Id, default);

        var kinds = list.Select(r => r.Kind).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "BalanceStatement", "SettlementQuote", "Dispute", "Complaint", "MarketingOptions", "Restructure", "ReplacementCopy", "DebtReview", "DeliveryPreference"
        }, kinds);
        Assert.All(list, r => Assert.False(string.IsNullOrWhiteSpace(r.Status)));
        foreach (var kind in new[] { "BalanceStatement", "SettlementQuote", "Dispute", "Complaint", "DebtReview" })
            Assert.NotNull(list.First(r => r.Kind == kind).DueOn);
        Assert.Equal(list.OrderByDescending(r => r.RequestedAt).Select(r => r.Id + r.Kind), list.Select(r => r.Id + r.Kind));

        var other = await h.OtherAsync();
        Assert.Empty(await h.Requests.RequestsAsync(other.Id, default));
    }

    [Fact]
    public async Task An_open_request_past_its_due_date_is_shown_as_overdue()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        await h.Requests.DisputeAsync(h.Customer.Id, h.Loan.Id, "This entry is wrong", null, 10m, default);
        var dispute = await h.Db.Disputes.SingleAsync();
        dispute.ResponseDue = TestDb.Today.AddDays(-2);
        await h.Db.SaveChangesAsync();

        var row = (await h.Requests.RequestsAsync(h.Customer.Id, default)).Single(r => r.Kind == "Dispute");

        Assert.True(row.Overdue);
        Assert.Equal(dispute.ResponseDue, row.DueOn);
    }

    [Fact]
    public void The_written_confirmation_gives_the_reference_the_due_date_and_that_it_costs_nothing()
    {
        var text = PortalRequestRules.Confirmation("Thandi Nkosi", "a dispute about loan LN-1", "DP-000001", new DateOnly(2026, 5, 20));

        Assert.Contains("Hello Thandi Nkosi", text);
        Assert.Contains("DP-000001", text);
        Assert.Contains("20 May 2026", text);
        Assert.Contains("costs you nothing", text);
        Assert.Contains("This has been done", PortalRequestRules.Confirmation("A", "b", "R", null));
        Assert.Empty(MessageSafeguards.Scan(text));
    }

    [Fact]
    public async Task A_preference_or_debit_order_change_made_with_someone_elses_account_is_refused()
    {
        var h = await PortalHarness.CreateAsync();
        var other = await h.OtherAsync();
        var otherUser = await h.Db.Users.SingleAsync(u => u.CustomerId == other.Id);

        var preference = await h.Requests.PreferenceAsync(h.Customer.Id, otherUser.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Sms", null, null, null, null, null, "x"), default);
        var debit = await h.Requests.ChangeDebitOrderAsync(h.Customer.Id, otherUser.Id, h.Loan.Id, true, "v1", "x", default);

        Assert.Equal(404, preference.Status);
        Assert.Equal(404, debit.Status);
    }
}

public class PortalScopingTests
{
    // Every action on the portal controller. Adding one means adding it to the scoping test below.
    private static readonly string[] ExpectedActions =
    [
        "Balance", "CancelDebitOrder", "ChangeDebitOrder", "Complaint", "Copy", "DebitOrder", "DebtReview", "Dispute", "Documents", "Download", "Loan", "Loans", "MarketingChoices",
        "Marketing", "Open", "MarkRead", "MarkUnread", "Options", "Payments", "Preference", "Reasons", "ReadAll", "Requests", "Restructure", "Schedule", "Settlement", "Unread", "Inbox", "Information"
    ];

    [Fact]
    public void The_portal_controller_is_for_applicants_only_and_its_action_list_is_known()
    {
        var authorize = typeof(PortalController).GetCustomAttributes<AuthorizeAttribute>(false).Single();
        var actions = typeof(PortalController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).ToList();

        Assert.Equal(Roles.Applicant, authorize.Roles);
        Assert.Equal(ExpectedActions.OrderBy(a => a), actions.OrderBy(a => a));
        Assert.DoesNotContain(typeof(PortalController).GetMethods().SelectMany(m => m.GetCustomAttributes()), a => a is AllowAnonymousAttribute);
    }

    [Fact]
    public async Task Every_portal_endpoint_refuses_another_consumers_loan_document_request_or_message()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var start = h.Loan.DisbursementDate;
        var statement = (await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default)).Value!;
        h.S.H.Application.Status = ApplicationStatus.Declined;
        await h.Db.SaveChangesAsync();
        var message = await h.Db.InboxMessages.FirstAsync();
        var other = await h.OtherAsync();
        var c = h.ControllerFor(other.Id);
        var loan = h.Loan.Id;

        Assert.Equal(404, (await c.Loan(loan, default)).Status());
        Assert.Equal(404, (await c.Schedule(loan, default)).Status());
        Assert.Equal(404, (await c.Payments(loan, default)).Status());
        Assert.Equal(404, (await c.DebitOrder(loan, default)).Status());
        Assert.Equal(404, (await c.Download($"statement-{statement.Id}", default)).Status());
        Assert.Equal(404, (await c.Balance(new PortalBalanceRequest(loan, null, null), default)).Status());
        Assert.Equal(404, (await c.Settlement(new PortalSettlementRequest(loan, null), default)).Status());
        Assert.Equal(404, (await c.Dispute(new PortalDisputeRequest(loan, "This entry is wrong", null, 10m), default)).Status());
        Assert.Equal(404, (await c.Reasons(new PortalReasonsRequest(h.S.H.Application.Id), default)).Status());
        Assert.Equal(404, (await c.Copy(new PortalCopyRequest($"statement-{statement.Id}"), default)).Status());
        Assert.Equal(404, (await c.CancelDebitOrder(new PortalCancelDebitOrderRequest(loan, null), default)).Status());
        Assert.Equal(404, (await c.ChangeDebitOrder(new PortalChangeDebitOrderRequest(loan, true, "v1", "token"), default)).Status());
        Assert.Equal(404, (await c.Complaint(new PortalComplaintRequest(loan, "Service", "About a loan that is not mine"), default)).Status());
        Assert.Equal(404, (await c.Restructure(new PortalRestructureRequest(loan, ChangeSubject.ExtendTerm, "Give me longer to pay"), default)).Status());
        Assert.Equal(404, (await c.Preference(new PortalPreferenceRequest(PreferenceKind.DocumentDelivery, "Sms", null, null, null, null, null, "token"), default)).Status());
        Assert.Equal(404, (await c.Open(message.Id, default)).Status());
        Assert.Equal(404, (await c.MarkRead(message.Id, default)).Status());
        Assert.Equal(404, (await c.MarkUnread(message.Id, default)).Status());

        Assert.Null((await h.Db.InboxMessages.FindAsync(message.Id))!.ReadAt);
        Assert.Empty(h.Db.Disputes);
        Assert.Empty(h.Db.Complaints);
        Assert.Empty(h.Db.ChangeRequests);
        Assert.Empty(h.Db.ReasonRequests);
        Assert.Empty(h.Db.BalanceRequests);
        Assert.Empty(h.Db.SettlementQuotes);
        Assert.Equal(DeliveryChannel.Email, h.Customer.PreferredDelivery);
    }

    [Fact]
    public async Task The_lists_and_the_debt_review_and_marketing_forms_only_ever_touch_the_callers_own_records()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var other = await h.OtherAsync();
        var c = h.ControllerFor(other.Id);

        Assert.Empty((IEnumerable<LoanSummaryView>)((OkObjectResult)await c.Loans(default)).Value!);
        Assert.Empty((IEnumerable<PortalRequestView>)((OkObjectResult)await c.Requests(default)).Value!);
        Assert.Equal(0, ((InboxPage)((OkObjectResult)await c.Inbox(false, null, 0, 50, default)).Value!).Total);
        Assert.Contains("\"items\":[]", System.Text.Json.JsonSerializer.Serialize(((OkObjectResult)await c.Documents(default)).Value).Replace(" ", ""));

        await c.DebtReview(new PortalDebtReviewRequest("Counsellor", null, null), default);
        await c.Marketing(new PortalMarketingRequest(true, true, true, true), default);

        Assert.Equal(LoanStatus.Active, (await h.Db.Loans.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(DebtReviewStatus.None, (await h.Db.Customers.AsNoTracking().SingleAsync(x => x.Id == h.Customer.Id)).DebtReviewStatus);
        Assert.All(h.Db.DebtReviewCases, r => Assert.Equal(other.Id, r.CustomerId));
        Assert.All(h.Db.MarketingPreferences, p => Assert.Equal(other.Id, p.CustomerId));
        Assert.Empty(await h.Requests.RequestsAsync(h.Customer.Id, default));
    }

    [Fact]
    public async Task A_signed_in_user_with_no_customer_record_gets_nothing()
    {
        var h = await PortalHarness.CreateAsync();
        var c = h.ControllerFor(null);

        Assert.IsType<NotFoundResult>(await c.Loans(default));
        Assert.IsType<NotFoundResult>(await c.Documents(default));
        Assert.IsType<NotFoundResult>(await c.Requests(default));
        Assert.IsType<NotFoundResult>(await c.Inbox(false, null, 0, 50, default));
        Assert.IsType<NotFoundResult>(await c.Complaint(new PortalComplaintRequest(null, "Service", "Anything at all"), default));
    }

    [Fact]
    public async Task The_owner_reaches_everything_through_the_controller()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var c = h.ControllerFor(h.Customer.Id);

        Assert.IsType<OkObjectResult>(await c.Loan(h.Loan.Id, default));
        Assert.IsType<OkObjectResult>(await c.Schedule(h.Loan.Id, default));
        Assert.IsType<OkObjectResult>(await c.Payments(h.Loan.Id, default));
        Assert.IsType<OkObjectResult>(await c.Requests(default));
        Assert.IsType<OkObjectResult>(c.Options());
        Assert.IsType<OkObjectResult>(await c.Unread(default));
        var key = (await h.Portal.DocumentsAsync(h.Customer.Id, default)).First().Key;
        var file = Assert.IsType<FileContentResult>(await c.Download(key, default));
        Assert.StartsWith("text/html", file.ContentType);
        var inbox = (InboxPage)((OkObjectResult)await c.Inbox(false, null, 0, 50, default)).Value!;
        Assert.IsType<OkObjectResult>(await c.Open(inbox.Items[0].Id, default));
        Assert.IsType<OkObjectResult>(await c.ReadAll(default));
    }
}
