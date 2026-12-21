using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class CommunicationRuleTests
{
    [Theory]
    [InlineData("Form27", true)]
    [InlineData("ChangeNotice", true)]
    [InlineData("DefaultNoticeCopy", true)]
    [InlineData("Statement", false)]
    [InlineData("Quotation", false)]
    [InlineData("PaidUpLetter", false)]
    public void Only_the_notices_the_law_wants_delivered_a_certain_way_are_required_notices(string type, bool required)
    {
        Assert.Equal(required, InboxClassifier.IsLegalNotice(type));
    }

    [Fact]
    public void Only_the_default_notice_copy_is_a_courtesy_copy()
    {
        Assert.True(InboxClassifier.IsCourtesyCopy("DefaultNoticeCopy"));
        Assert.False(InboxClassifier.IsCourtesyCopy("Form27"));
        Assert.False(InboxClassifier.IsCourtesyCopy("Statement"));
        Assert.Contains("registered mail", InboxClassifier.CourtesyNote);
    }

    [Theory]
    [InlineData("Statement", InboxKind.Statement)]
    [InlineData("BalanceStatement", InboxKind.Statement)]
    [InlineData("SettlementQuote", InboxKind.Receipt)]
    [InlineData("PaidUpLetter", InboxKind.Receipt)]
    [InlineData("Form27", InboxKind.Notice)]
    [InlineData("DefaultNoticeCopy", InboxKind.Notice)]
    [InlineData("RequestConfirmation", InboxKind.Confirmation)]
    [InlineData("PayoutConfirmation", InboxKind.Alert)]
    [InlineData("Quotation", InboxKind.Document)]
    [InlineData("AgreementCopy", InboxKind.Document)]
    public void Each_document_type_has_a_kind_in_the_inbox(string type, InboxKind kind)
    {
        Assert.Equal(kind, InboxClassifier.KindFor(type));
    }

    [Theory]
    [InlineData("Your code is 123456. It works for 10 minutes.", true)]
    [InlineData("Your security code is 654321", true)]
    [InlineData("Your verification code: 4821", true)]
    [InlineData("Your account recovery code is 998877", true)]
    [InlineData("Statement ST-000123 for account LN-000001", false)]
    [InlineData("Your instalment of R100.00 is due on 5 May", false)]
    [InlineData("Use the code word we agreed", false)]
    public void A_one_time_code_is_recognised_so_it_is_never_kept(string text, bool isCode)
    {
        Assert.Equal(isCode, InboxClassifier.ContainsOneTimeCode("Message", text));
    }

    private static InboxMessage Msg(InboxKind kind, DateTime at, InboxStatus status = InboxStatus.Delivered) => new() { Kind = kind, CreatedAt = at, Status = status, CustomerId = 1 };

    [Fact]
    public void The_weekly_limit_counts_reminders_arrears_and_marketing_in_the_seven_days_up_to_the_date()
    {
        var asOf = new DateOnly(2026, 3, 10);
        var messages = new[]
        {
            Msg(InboxKind.Reminder, new DateTime(2026, 3, 10, 8, 0, 0, DateTimeKind.Utc)),
            Msg(InboxKind.ArrearsMessage, new DateTime(2026, 3, 4, 8, 0, 0, DateTimeKind.Utc)),
            Msg(InboxKind.Marketing, new DateTime(2026, 3, 6, 8, 0, 0, DateTimeKind.Utc)),
            Msg(InboxKind.Reminder, new DateTime(2026, 3, 3, 8, 0, 0, DateTimeKind.Utc)),
            Msg(InboxKind.Statement, new DateTime(2026, 3, 9, 8, 0, 0, DateTimeKind.Utc)),
            Msg(InboxKind.Notice, new DateTime(2026, 3, 9, 8, 0, 0, DateTimeKind.Utc)),
            Msg(InboxKind.Reminder, new DateTime(2026, 3, 9, 8, 0, 0, DateTimeKind.Utc), InboxStatus.Failed)
        };

        Assert.Equal(3, ContactLimit.Count(messages, asOf));
        Assert.False(ContactLimit.Reached(2, 3));
        Assert.True(ContactLimit.Reached(3, 3));
        Assert.False(ContactLimit.Reached(100, 0));
    }

    private static RepaymentSchedule Row(int id, DateOnly due, decimal paid = 0m) =>
        new() { Id = id, InstallmentNumber = id, DueDate = due, PrincipalDue = 100m, InterestDue = 10m, FeesDue = 5m, PrincipalPaid = Math.Min(paid, 100m), InterestPaid = paid > 100m ? Math.Min(paid - 100m, 10m) : 0m, FeesPaid = paid > 110m ? paid - 110m : 0m };

    [Fact]
    public void A_reminder_is_planned_inside_the_window_and_not_before_it()
    {
        var due = new DateOnly(2026, 4, 10);
        var schedule = new[] { Row(1, due) };

        Assert.Single(ReminderPlanner.Plan(schedule, due.AddDays(-3), 3, 3));
        Assert.Single(ReminderPlanner.Plan(schedule, due, 3, 3));
        Assert.Empty(ReminderPlanner.Plan(schedule, due.AddDays(-4), 3, 3));
        var planned = ReminderPlanner.Plan(schedule, due.AddDays(-1), 3, 3).Single();
        Assert.Equal(PlannedKind.Reminder, planned.Kind);
        Assert.Equal(115m, planned.Amount);
    }

    [Fact]
    public void An_arrears_message_is_planned_after_the_set_number_of_days_and_repeats_about_monthly()
    {
        var due = new DateOnly(2026, 4, 10);
        var schedule = new[] { Row(1, due), Row(2, due.AddMonths(1)) };

        Assert.Empty(ReminderPlanner.Plan(schedule, due.AddDays(2), 0, 3));
        var first = ReminderPlanner.Plan(schedule, due.AddDays(3), 0, 3).Single();
        var later = ReminderPlanner.Plan(schedule, due.AddDays(31), 0, 3).Single(p => p.Kind == PlannedKind.Arrears);

        Assert.Equal(PlannedKind.Arrears, first.Kind);
        Assert.Equal(3, first.DaysOverdue);
        Assert.Equal("arrears:1:0", first.Key);
        Assert.Equal("arrears:1:1", later.Key);
        Assert.Equal(115m, first.Amount);
    }

    [Fact]
    public void An_instalment_that_is_paid_gets_no_message()
    {
        var due = new DateOnly(2026, 4, 10);

        Assert.Empty(ReminderPlanner.Plan([Row(1, due, 115m)], due.AddDays(-1), 3, 3));
        Assert.Empty(ReminderPlanner.Plan([Row(1, due, 115m)], due.AddDays(10), 3, 3));
    }

    [Theory]
    [InlineData(LoanStatus.UnderDebtReview, false, false, false, PlannedKind.Reminder)]
    [InlineData(LoanStatus.Active, true, false, false, PlannedKind.Reminder)]
    [InlineData(LoanStatus.SuspendedByCourt, false, false, false, PlannedKind.Arrears)]
    [InlineData(LoanStatus.Active, false, true, false, PlannedKind.Reminder)]
    [InlineData(LoanStatus.InEnforcement, false, false, false, PlannedKind.Arrears)]
    [InlineData(LoanStatus.Closed, false, false, false, PlannedKind.Reminder)]
    [InlineData(LoanStatus.Active, false, false, true, PlannedKind.Arrears)]
    public void No_message_goes_during_a_debt_review_a_court_suspension_enforcement_or_after_closure(LoanStatus status, bool review, bool court, bool dispute, PlannedKind kind)
    {
        Assert.NotNull(ReminderPlanner.Suppression(status, review, court, dispute, kind));
    }

    [Theory]
    [InlineData(LoanStatus.Active, PlannedKind.Reminder)]
    [InlineData(LoanStatus.InArrears, PlannedKind.Arrears)]
    [InlineData(LoanStatus.DefaultNoticeSent, PlannedKind.Arrears)]
    [InlineData(LoanStatus.Restructured, PlannedKind.Reminder)]
    public void A_loan_that_is_serviced_normally_can_get_messages(LoanStatus status, PlannedKind kind)
    {
        Assert.Null(ReminderPlanner.Suppression(status, false, false, false, kind));
    }

    [Fact]
    public void A_dispute_stops_arrears_messages_but_not_a_reminder()
    {
        Assert.Null(ReminderPlanner.Suppression(LoanStatus.Active, false, false, true, PlannedKind.Reminder));
        Assert.NotNull(ReminderPlanner.Suppression(LoanStatus.Active, false, false, true, PlannedKind.Arrears));
    }

    [Theory]
    [InlineData("We will have you arrested if you do not pay")]
    [InlineData("You could go to jail for this debt")]
    [InlineData("This is a criminal matter")]
    [InlineData("We will take you to court on Monday")]
    [InlineData("Our lawyers will contact you")]
    [InlineData("We will start legal action")]
    [InlineData("We will blacklist you at the credit bureau")]
    [InlineData("We will tell your employer about this")]
    [InlineData("The sheriff will come to your house")]
    [InlineData("We will repossess your car")]
    [InlineData("This is your final warning")]
    [InlineData("Pay now or else")]
    public void Wording_that_threatens_action_the_law_does_not_allow_is_found(string text)
    {
        Assert.NotEmpty(MessageSafeguards.Scan(text));
    }

    [Fact]
    public void Polite_plain_wording_passes_the_scan()
    {
        Assert.Empty(MessageSafeguards.Scan("Hello Thandi, your instalment of R100.00 is due on 5 May. You can pay on our website at no extra cost. If you find it hard to pay, please talk to us."));
        Assert.NotEmpty(MessageSafeguards.Scan("   "));
        Assert.NotEmpty(MessageSafeguards.Scan("Your PIN is 12345"));
    }

    [Theory]
    [InlineData(TemplateType.PaymentReminder)]
    [InlineData(TemplateType.ArrearsMessage)]
    public void The_seeded_message_templates_are_valid_polite_and_clear_of_unlawful_wording(TemplateType type)
    {
        Assert.Empty(TemplateEngine.Validate(type, DefaultTemplates.For(type)));
        Assert.Empty(MessageSafeguards.Scan(DefaultTemplates.For(type)));
        Assert.Empty(ProhibitedClauses.Scan(DefaultTemplates.For(type)));
    }

    [Fact]
    public void A_message_is_blocked_when_it_is_not_the_wording_of_the_approved_template()
    {
        var approved = new DocumentTemplate { Type = TemplateType.PaymentReminder, Body = "Hello {{ConsumerName}}", Status = TemplateStatus.Approved, EffectiveFrom = TestDb.Today.AddDays(-1) };

        Assert.Empty(MessageSafeguards.Check("Hello Thandi", approved, true, "Hello Thandi"));
        Assert.Contains("not the wording", MessageSafeguards.Check("Hello Thandi, pay up", approved, true, "Hello Thandi").Single());
        Assert.Contains("no approved template", MessageSafeguards.Check("Hello", null, true, null).Single());
    }

    [Fact]
    public void A_draft_template_is_allowed_only_in_test_mode()
    {
        var draft = new DocumentTemplate { Type = TemplateType.PaymentReminder, Body = "Hello", Status = TemplateStatus.Draft };
        var future = new DocumentTemplate { Type = TemplateType.PaymentReminder, Body = "Hello", Status = TemplateStatus.Approved, EffectiveFrom = TestDb.Today.AddDays(2) };

        Assert.NotEmpty(MessageSafeguards.Check("Hello", draft, true, "Hello"));
        Assert.Empty(MessageSafeguards.Check("Hello", draft, false, "Hello"));
        Assert.NotEmpty(MessageSafeguards.Check("Hello", future, true, "Hello"));
    }

    [Fact]
    public void An_approved_template_with_threatening_wording_is_still_blocked()
    {
        var bad = new DocumentTemplate { Type = TemplateType.ArrearsMessage, Body = "Pay or we will have you arrested", Status = TemplateStatus.Approved, EffectiveFrom = TestDb.Today.AddDays(-1) };

        Assert.Contains(MessageSafeguards.Check(bad.Body, bad, true, bad.Body), r => r.Contains("arrest"));
    }
}

public class InboxCaptureTests
{
    [Fact]
    public async Task A_statement_sent_by_the_existing_delivery_path_lands_in_the_inbox_with_its_times()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var start = h.Loan.DisbursementDate;

        var statement = await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default);

        Assert.True(statement.Ok, statement.Error);
        var message = await h.Db.InboxMessages.SingleAsync(m => m.DocumentType == "Statement" && m.DocumentId == statement.Value!.Id);
        Assert.Equal(InboxKind.Statement, message.Kind);
        Assert.Equal(h.Customer.Id, message.CustomerId);
        Assert.Equal(DeliveryChannel.Email, message.Channel);
        Assert.Equal(statement.Value!.Text, message.Body);
        Assert.Equal(statement.Value.Hash, message.DocumentHash);
        Assert.Equal(Hashing.Sha(message.Body), message.BodyHash);
        Assert.NotNull(message.SentAt);
        Assert.NotNull(message.DeliveredAt);
        Assert.Null(message.ReadAt);
        Assert.False(message.IsCourtesyCopy);
        Assert.Single(h.Sender.Sent, s => s.Subject.StartsWith("Statement"));
    }

    [Fact]
    public async Task Documents_sent_before_this_feature_existed_also_reach_the_inbox_through_the_same_path()
    {
        var h = await PortalHarness.CreateAsync();

        // The signed agreement was delivered when the loan was made, through the original delivery service.
        var inbox = await h.Db.InboxMessages.Where(m => m.CustomerId == h.Customer.Id).ToListAsync();

        Assert.Contains(inbox, m => m.DocumentType == Delivery.AgreementCopy && m.Kind == InboxKind.Document);
        Assert.Equal(await h.Db.DeliveryRecords.CountAsync(), inbox.Count);
    }

    [Fact]
    public async Task A_post_or_in_person_preference_is_recorded_with_the_right_delivery_status()
    {
        var h = await PortalHarness.CreateAsync();
        h.Customer.PreferredDelivery = DeliveryChannel.Post;
        await h.Db.SaveChangesAsync();

        await h.Delivery.SendAsync(h.Customer, null, "Statement", 99, "hash", "Posted statement", "Body", false, default);
        h.Customer.PreferredDelivery = DeliveryChannel.InPerson;
        await h.Delivery.SendAsync(h.Customer, null, "Statement", 100, "hash", "Collected statement", "Body", false, default);
        await h.Db.SaveChangesAsync();

        var posted = await h.Db.InboxMessages.SingleAsync(m => m.DocumentId == 99);
        var collected = await h.Db.InboxMessages.SingleAsync(m => m.DocumentId == 100);
        Assert.Equal(InboxStatus.Sent, posted.Status);
        Assert.Null(posted.DeliveredAt);
        Assert.Equal(InboxStatus.Delivered, collected.Status);
        Assert.NotNull(collected.DeliveredAt);
    }

    [Fact]
    public async Task A_marketing_send_is_kept_in_the_inbox_and_a_blocked_one_is_not()
    {
        var h = await PortalHarness.CreateAsync();
        var author = new MarketingService(h.Db, h.S.Parameters, h.Sender, new TestUser(7, "author"));
        var approver = new MarketingService(h.Db, h.S.Parameters, h.Sender, new TestUser(8, "approver"));
        var item = (await author.CreateAsync(CommunicationKind.Advertisement, "Our loans", "Borrow from R{{MinAmount}} at {{FirstLoanRate}}% a month.", h.Loan.LoanProductId, "Email", default)).Value!;
        Assert.True((await approver.ApproveAsync(item.Id, default)).Ok);

        var sent = await approver.SendAsync(item.Id, [h.Customer.Id], default);
        await approver.SavePreferenceAsync(h.Customer.Id, false, false, true, false, "Website", default);
        var blocked = await approver.SendAsync(item.Id, [h.Customer.Id], default);

        Assert.False(sent.Value!.Single().Blocked);
        Assert.True(blocked.Value!.Single().Blocked);
        var marketing = await h.Db.InboxMessages.Where(m => m.Kind == InboxKind.Marketing).ToListAsync();
        Assert.Single(marketing);
        Assert.Equal("Our loans", marketing[0].Subject);
        Assert.Contains("%", marketing[0].Body);
    }

    [Fact]
    public async Task A_one_time_code_is_never_stored_in_the_inbox()
    {
        var h = await PortalHarness.CreateAsync();
        var before = await h.Db.InboxMessages.CountAsync();

        await h.P.StepUpAsync();
        await h.Delivery.SendAsync(h.Customer, null, "LegalNotice", 5, "h", "Your security code", "Your code is 123456. Never share it.", false, default);
        await h.Db.SaveChangesAsync();

        Assert.Equal(before, await h.Db.InboxMessages.CountAsync());
        Assert.DoesNotContain(await h.Db.InboxMessages.ToListAsync(), m => m.Body.Contains("Your code is"));
        Assert.Contains(h.P.OtpSender.Sent, s => s.Body.Contains("Your code is"));
    }

    [Fact]
    public async Task A_required_notice_goes_to_the_address_for_notices_and_is_marked_required()
    {
        var h = await PortalHarness.CreateAsync();
        h.Customer.NoticeEmail = "legal-notices@example.com";
        await h.Db.SaveChangesAsync();

        await h.Delivery.SendAsync(h.Customer, null, "Form27", 7, "h", "Form 27 notice", "Notice text", false, default);
        await h.Db.SaveChangesAsync();

        Assert.Equal("legal-notices@example.com", h.Sender.Sent.Last().Customer.Email);
        var message = await h.Db.InboxMessages.SingleAsync(m => m.DocumentType == "Form27");
        Assert.True(message.IsRequiredNotice);
        Assert.False(message.IsCourtesyCopy);
        Assert.Contains("legal-notices@example.com", message.RouteNote);
        Assert.Equal("thandi@example.com", h.Customer.Email);
    }

    [Fact]
    public async Task A_posted_legal_notice_records_the_latest_address_for_notices()
    {
        var h = await PortalHarness.CreateAsync();
        h.Customer.PreferredDelivery = DeliveryChannel.Post;
        h.Db.NoticeAddresses.Add(new NoticeAddress { Customer = h.Customer, Address = "55 New Street, Cape Town, 8001", Source = AddressSource.WrittenRequest, RecordedBy = "t" });
        await h.Db.SaveChangesAsync();

        await h.Delivery.SendAsync(h.Customer, null, "ChangeNotice", 3, "h", "Notice of change", "Text", false, default);
        await h.Db.SaveChangesAsync();

        Assert.Contains("55 New Street", (await h.Db.InboxMessages.SingleAsync(m => m.DocumentType == "ChangeNotice")).RouteNote);
    }

    [Fact]
    public async Task The_inbox_copy_of_a_default_notice_is_a_courtesy_copy_and_never_proof_of_delivery()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 3);
        await h.Collections.DetectDefaultsAsync(TestDb.Today, default);
        await h.Collections.SetNoticePreferenceAsync(h.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);

        var notice = (await h.Collections.CreateNoticeAsync(h.Loan.Id, default)).Value!;

        var copy = await h.Db.InboxMessages.SingleAsync(m => m.DocumentType == "DefaultNoticeCopy");
        Assert.True(copy.IsCourtesyCopy);
        Assert.True(copy.IsRequiredNotice);
        Assert.Contains("courtesy copy", copy.RouteNote);
        Assert.Equal(DeliveryChannel.Email, copy.Channel);
        Assert.NotNull(copy.DeliveredAt);
        Assert.NotNull(notice.CourtesyEmailAt);

        // The copy was delivered, yet the notice is not delivered in the way section 129 needs, so enforcement stays blocked.
        Assert.Null(notice.DeliveredOn);
        var eligibility = await h.Collections.CheckEligibilityAsync(h.Loan.Id, default);
        Assert.False(eligibility.Value!.Eligible);
        var started = await h.Collections.StartEnforcementAsync(h.Loan.Id, EnforcementKind.LegalHandover, null, default);
        Assert.False(started.Ok);
        Assert.Empty(h.Db.EnforcementRecords);
    }

    [Fact]
    public async Task An_email_copy_does_not_stand_in_for_the_registered_mail_proof_even_after_the_waiting_days()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 3);
        await h.Collections.DetectDefaultsAsync(TestDb.Today, default);
        await h.Collections.SetNoticePreferenceAsync(h.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        var notice = (await h.Collections.CreateNoticeAsync(h.Loan.Id, default)).Value!;
        notice.CreatedAt = DateTime.UtcNow.AddDays(-60);
        await h.Db.SaveChangesAsync();

        var withoutProof = await h.Collections.StartEnforcementAsync(h.Loan.Id, EnforcementKind.LegalHandover, null, default);
        await h.Collections.RecordDeliveryAsync(notice.Id, "RR123", "Post office confirmation 55", null, null, TestDb.Today.AddDays(-30), default);
        var withProof = await h.Collections.StartEnforcementAsync(h.Loan.Id, EnforcementKind.LegalHandover, null, default);

        Assert.False(withoutProof.Ok);
        Assert.True(withProof.Ok, withProof.Error);
    }

    [Fact]
    public async Task A_notice_of_change_still_follows_the_five_business_day_workflow_and_is_also_in_the_inbox()
    {
        var h = await PortalHarness.CreateAsync();
        var change = await h.Changes.RequestAsync(h.Loan.Id, ChangeSubject.InterestRate, "Rate review", h.Loan.MonthlyInterestRatePercent, h.Loan.MonthlyInterestRatePercent + 1m, false, true, default);
        Assert.Equal(ChangeStatus.NoticeScheduled, change.Value!.Status);

        var delivered = await h.Changes.DeliverNoticeAsync(change.Value.Id, default);

        Assert.True(delivered.Ok, delivered.Error);
        Assert.Equal(await h.S.Days.AddAsync(TestDb.Today, 5, default), delivered.Value!.EarliestEffective);
        var message = await h.Db.InboxMessages.SingleAsync(m => m.DocumentType == "ChangeNotice");
        Assert.True(message.IsRequiredNotice);
        Assert.Equal(InboxKind.Notice, message.Kind);
        Assert.False(message.IsCourtesyCopy);
    }

    [Fact]
    public async Task An_inbox_message_cannot_be_edited_but_it_can_be_marked_read()
    {
        var h = await PortalHarness.CreateAsync();
        var message = await h.Db.InboxMessages.FirstAsync();

        message.ReadAt = DateTime.UtcNow;
        await h.Db.SaveChangesAsync();
        message.Body = "Something else";

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
    }
}

public class InboxServiceTests
{
    [Fact]
    public async Task Opening_a_message_marks_it_read_once_and_the_unread_count_follows()
    {
        var h = await PortalHarness.CreateAsync(monthsAgo: 1);
        var start = h.Loan.DisbursementDate;
        await h.Statements.GenerateAsync(h.Loan.Id, start, start.AddMonths(1).AddDays(-1), false, default);
        var unread = await h.Inbox.UnreadCountAsync(h.Customer.Id, default);
        Assert.True(unread >= 2);

        var page = await h.Inbox.ListAsync(h.Customer.Id, true, null, 0, 50, default);
        var id = page.Items[0].Id;
        var opened = await h.Inbox.OpenAsync(h.Customer.Id, id, default);
        var firstRead = opened.Value!.ReadAt;
        await Task.Delay(5);
        var again = await h.Inbox.OpenAsync(h.Customer.Id, id, default);

        Assert.True(opened.Ok);
        Assert.NotNull(firstRead);
        Assert.Equal(firstRead, again.Value!.ReadAt);
        Assert.Equal(unread - 1, await h.Inbox.UnreadCountAsync(h.Customer.Id, default));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Inbox.Read" && a.EntityId == id);
    }

    [Fact]
    public async Task A_message_can_be_marked_unread_again_and_everything_can_be_marked_read()
    {
        var h = await PortalHarness.CreateAsync();
        var id = (await h.Db.InboxMessages.FirstAsync()).Id;
        await h.Inbox.MarkAsync(h.Customer.Id, id, true, default);
        Assert.Equal(0, await h.Inbox.UnreadCountAsync(h.Customer.Id, default) - (await h.Db.InboxMessages.CountAsync(m => m.ReadAt == null)));

        var unread = await h.Inbox.MarkAsync(h.Customer.Id, id, false, default);
        var marked = await h.Inbox.MarkAllReadAsync(h.Customer.Id, default);

        Assert.Null(unread.Value!.ReadAt);
        Assert.True(marked >= 1);
        Assert.Equal(0, await h.Inbox.UnreadCountAsync(h.Customer.Id, default));
    }

    [Fact]
    public async Task The_history_lists_every_message_newest_first_with_a_short_preview()
    {
        var h = await PortalHarness.CreateAsync();
        await h.Delivery.SendAsync(h.Customer, null, "Statement", 77, "h", "Newest", new string('x', 400), false, default);
        await h.Db.SaveChangesAsync();

        var page = await h.Inbox.ListAsync(h.Customer.Id, false, null, 0, 50, default);

        Assert.Equal(await h.Db.InboxMessages.CountAsync(), page.Total);
        Assert.Equal("Newest", page.Items[0].Subject);
        Assert.True(page.Items[0].Preview.Length <= 143);
        Assert.All(page.Items, i => Assert.NotNull(i.SentAt));
        var statements = await h.Inbox.ListAsync(h.Customer.Id, false, InboxKind.Statement, 0, 50, default);
        Assert.All(statements.Items, i => Assert.Equal(InboxKind.Statement, i.Kind));
    }

    [Fact]
    public async Task A_consumer_cannot_open_or_mark_another_consumers_message()
    {
        var h = await PortalHarness.CreateAsync();
        var other = await h.OtherAsync();
        var id = (await h.Db.InboxMessages.FirstAsync()).Id;

        Assert.Equal(404, (await h.Inbox.OpenAsync(other.Id, id, default)).Status);
        Assert.Equal(404, (await h.Inbox.MarkAsync(other.Id, id, true, default)).Status);
        Assert.Equal(0, (await h.Inbox.ListAsync(other.Id, false, null, 0, 50, default)).Total);
        Assert.Equal(0, await h.Inbox.UnreadCountAsync(other.Id, default));
        Assert.Equal(0, await h.Inbox.MarkAllReadAsync(other.Id, default));
        Assert.Null((await h.Db.InboxMessages.FindAsync(id))!.ReadAt);
    }

    [Fact]
    public async Task A_message_that_failed_to_send_is_not_shown_or_counted_as_unread()
    {
        var h = await PortalHarness.CreateAsync();
        var before = await h.Inbox.UnreadCountAsync(h.Customer.Id, default);
        InboxCapture.Add(h.Db, h.Customer, "Failed one", "Body", DeliveryChannel.Email, "x", "Reminder", 1, null, status: InboxStatus.Failed, kind: InboxKind.Reminder);
        await h.Db.SaveChangesAsync();

        var page = await h.Inbox.ListAsync(h.Customer.Id, false, null, 0, 50, default);

        Assert.Equal(before, await h.Inbox.UnreadCountAsync(h.Customer.Id, default));
        Assert.DoesNotContain(page.Items, i => i.Subject == "Failed one");
    }
}

public class ReminderServiceTests
{
    private static async Task<List<InboxMessage>> Of(PortalHarness h, InboxKind kind) => await h.Db.InboxMessages.Where(m => m.Kind == kind).ToListAsync();

    [Fact]
    public async Task A_reminder_goes_out_the_set_number_of_days_before_the_due_date_from_the_template()
    {
        var h = await PortalHarness.CreateAsync();
        var row = h.Row(1);

        var early = await h.Reminders.RunAsync(row.DueDate.AddDays(-4), default);
        var result = await h.Reminders.RunAsync(row.DueDate.AddDays(-3), default);

        Assert.Equal(0, early.Sent);
        Assert.Equal(1, result.Sent);
        var message = (await Of(h, InboxKind.Reminder)).Single();
        Assert.Contains(h.Loan.LoanNumber, message.Body);
        Assert.Contains($"R{Money.Rand(row.Outstanding)}", message.Body);
        Assert.Contains("Thandi Nkosi", message.Body);
        Assert.Equal("PaymentReminder", message.TemplateKey);
        Assert.Equal(1, message.TemplateVersion);
        Assert.Equal(DeliveryChannel.Email, message.Channel);
        Assert.Equal(InboxStatus.Delivered, message.Status);
        Assert.NotNull(message.SentAt);
        Assert.Single(h.Sender.Sent, s => s.Subject.StartsWith("Payment reminder"));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Reminder.Sent");
    }

    [Fact]
    public async Task The_number_of_days_before_is_a_parameter()
    {
        var h = await PortalHarness.CreateAsync();
        await h.SetParameterAsync(ParameterKeys.ReminderDaysBefore, "7");

        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-7), default);

        Assert.Equal(1, result.Sent);
    }

    [Fact]
    public async Task An_arrears_message_goes_after_the_set_number_of_days_and_the_job_does_not_repeat_itself()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = h.Row(1).DueDate.AddDays(4);

        var first = await h.Reminders.RunAsync(asOf, default);
        var second = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, first.Sent);
        Assert.Equal(0, second.Sent);
        Assert.Equal(1, second.AlreadySent);
        var message = (await Of(h, InboxKind.ArrearsMessage)).Single();
        Assert.Contains("overdue", message.Body);
        Assert.Contains("4 days", message.Body);
        Assert.Equal("ArrearsMessage", message.TemplateKey);
        Assert.Empty(await Of(h, InboxKind.Reminder));
    }

    [Fact]
    public async Task Nothing_goes_out_in_production_until_the_template_is_approved_and_the_attempt_is_logged()
    {
        var h = await PortalHarness.CreateAsync(LendingMode.Production);
        var asOf = h.Row(1).DueDate.AddDays(-2);

        var blocked = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(0, blocked.Sent);
        Assert.Equal(1, blocked.Blocked);
        Assert.Empty(await Of(h, InboxKind.Reminder));
        Assert.DoesNotContain(h.Sender.Sent, s => s.Subject.StartsWith("Payment reminder"));
        var block = await h.Db.MessageBlocks.SingleAsync();
        Assert.Contains("no approved template", block.Reason);
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Message.Blocked");

        await h.ApproveMessageTemplatesAsync();
        var sent = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, sent.Sent);
        Assert.Single(await Of(h, InboxKind.Reminder));
    }

    [Fact]
    public async Task A_seeded_draft_template_is_approved_by_a_second_person_and_then_used()
    {
        var h = await PortalHarness.CreateAsync(LendingMode.Production);
        var template = await h.Db.DocumentTemplates.SingleAsync(t => t.Type == TemplateType.PaymentReminder);
        var legal = new TemplatesController(h.Db, new TestUser(2, "legal"), new RegulatoryParameters(h.Db)).WithContext();

        var approved = await legal.Approve(template.Id, new TemplateApprovalRequest { PlainLanguage = PlainLanguage.Checklist.Select(_ => true).ToArray(), EffectiveFrom = TestDb.Today }, default);
        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);

        Assert.NotNull(approved.Value);
        Assert.Equal(TemplateStatus.Draft, (await h.Db.DocumentTemplates.SingleAsync(t => t.Type == TemplateType.ArrearsMessage)).Status);
        Assert.Equal(1, result.Sent);
    }

    [Fact]
    public async Task The_weekly_limit_holds_back_the_extra_messages_and_logs_it()
    {
        var h = await PortalHarness.CreateAsync();
        await h.SetParameterAsync(ParameterKeys.ReminderDaysBefore, "40");
        await h.SetParameterAsync(ParameterKeys.ArrearsMessageAfterDays, "1");
        await h.SetParameterAsync(ParameterKeys.MaxContactsPerWeek, "1");
        var asOf = h.Row(1).DueDate.AddDays(5);

        var held = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, held.Sent);
        Assert.Equal(1, held.WeeklyLimitReached);
        Assert.Contains("weekly limit", (await h.Db.MessageBlocks.SingleAsync()).Reason);

        await h.SetParameterAsync(ParameterKeys.MaxContactsPerWeek, "3");
        var rest = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, rest.Sent);
        Assert.Equal(1, rest.AlreadySent);
        Assert.Equal(2, (await h.Db.InboxMessages.CountAsync(m => m.Kind == InboxKind.Reminder || m.Kind == InboxKind.ArrearsMessage)));
    }

    [Fact]
    public async Task Contacts_from_an_earlier_week_do_not_count_against_the_limit()
    {
        var h = await PortalHarness.CreateAsync();
        await h.SetParameterAsync(ParameterKeys.MaxContactsPerWeek, "1");
        var asOf = h.Row(1).DueDate.AddDays(-2);
        InboxCapture.Add(h.Db, h.Customer, "Old", "Body", DeliveryChannel.Email, null, "Reminder", 1, null, kind: InboxKind.Reminder, at: asOf.AddDays(-7).ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc));
        await h.Db.SaveChangesAsync();

        var result = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, result.Sent);
    }

    [Fact]
    public async Task A_message_with_threatening_wording_is_blocked_and_logged_and_nothing_is_sent()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = h.Row(1).DueDate.AddDays(-1);

        var result = await h.Reminders.TrySendAsync(h.Customer, h.Loan, TemplateType.PaymentReminder, h.ReminderValues(), "Pay now or we will have you arrested.", "manual:1", 1, asOf, default);

        Assert.False(result.Ok);
        Assert.Empty(await Of(h, InboxKind.Reminder));
        Assert.DoesNotContain(h.Sender.Sent, s => s.Subject.StartsWith("Payment reminder"));
        var block = await h.Db.MessageBlocks.SingleAsync();
        Assert.Contains("arrest", block.Reason);
        Assert.Contains("arrested", block.Excerpt);
    }

    [Fact]
    public async Task A_message_that_is_not_the_template_wording_is_blocked_even_if_it_is_polite()
    {
        var h = await PortalHarness.CreateAsync();

        var result = await h.Reminders.TrySendAsync(h.Customer, h.Loan, TemplateType.PaymentReminder, h.ReminderValues(), "Hello, please pay when you can.", "manual:2", 1, TestDb.Today, default);

        Assert.False(result.Ok);
        Assert.Contains("not the wording", result.Error);
        Assert.Single(h.Db.MessageBlocks);
        Assert.Empty(await Of(h, InboxKind.Reminder));
    }

    [Fact]
    public async Task An_approved_template_that_gained_threatening_wording_is_blocked_by_the_daily_run()
    {
        var h = await PortalHarness.CreateAsync();
        var template = await h.Db.DocumentTemplates.SingleAsync(t => t.Type == TemplateType.PaymentReminder);
        template.Body += "\nIf you do not pay we will take you to court.";
        await h.Db.SaveChangesAsync();

        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);

        Assert.Equal(0, result.Sent);
        Assert.Equal(1, result.Blocked);
        Assert.Contains("legal action", (await h.Db.MessageBlocks.SingleAsync()).Reason);
        Assert.Empty(await Of(h, InboxKind.Reminder));
    }

    [Fact]
    public async Task A_blocked_attempt_is_logged_once_not_every_day()
    {
        var h = await PortalHarness.CreateAsync(LendingMode.Production);
        var asOf = h.Row(1).DueDate.AddDays(-1);

        await h.Reminders.RunAsync(asOf, default);
        await h.Reminders.RunAsync(asOf, default);

        Assert.Single(h.Db.MessageBlocks);
    }

    [Fact]
    public async Task No_reminder_goes_to_a_loan_under_debt_review()
    {
        var h = await PortalHarness.CreateAsync();
        h.Loan.Status = LoanStatus.UnderDebtReview;
        h.Customer.DebtReviewStatus = DebtReviewStatus.UnderReview;
        await h.Db.SaveChangesAsync();

        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);
        var arrears = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(10), default);

        Assert.Equal(0, result.Sent + arrears.Sent);
        Assert.Equal(1, result.Suppressed);
        Assert.Equal(1, arrears.Suppressed);
        Assert.Empty(h.Db.InboxMessages.Where(m => m.Kind == InboxKind.Reminder || m.Kind == InboxKind.ArrearsMessage));
    }

    [Fact]
    public async Task A_debt_review_declared_by_the_customer_alone_also_stops_reminders()
    {
        var h = await PortalHarness.CreateAsync();
        h.Customer.DebtReviewStatus = DebtReviewStatus.Applied;
        await h.Db.SaveChangesAsync();

        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);

        Assert.Equal(0, result.Sent);
        Assert.Equal(1, result.Suppressed);
    }

    [Fact]
    public async Task No_reminder_goes_while_a_court_suspension_is_in_force()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = h.Row(1).DueDate.AddDays(-1);
        h.Db.LegalOrders.Add(new LegalOrder
        {
            LoanId = h.Loan.Id, Type = LegalOrderType.SuspendedUntil, OrderDate = asOf.AddDays(-5), EffectiveFrom = asOf.AddDays(-5), EffectiveTo = asOf.AddDays(30),
            CopyReference = "ORDER-1", Status = LegalOrderStatus.Applied, RecordedBy = "t"
        });
        await h.Db.SaveChangesAsync();

        var result = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(0, result.Sent);
        Assert.Equal(1, result.Suppressed);
    }

    [Fact]
    public async Task An_open_dispute_stops_the_arrears_message_but_the_reminder_still_goes()
    {
        var h = await PortalHarness.CreateAsync();
        await h.SetParameterAsync(ParameterKeys.ReminderDaysBefore, "40");
        await h.SetParameterAsync(ParameterKeys.ArrearsMessageAfterDays, "1");
        await h.Disputes.OpenAsync(h.Loan.Id, RequestChannel.Website, "I do not owe this", null, 10m, null, default);

        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(5), default);

        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Suppressed);
        Assert.Empty(await Of(h, InboxKind.ArrearsMessage));
        Assert.Single(await Of(h, InboxKind.Reminder));
    }

    [Fact]
    public async Task A_closed_loan_gets_no_messages()
    {
        var h = await PortalHarness.CreateAsync();
        h.Loan.Status = LoanStatus.Settled;
        await h.Db.SaveChangesAsync();

        var result = await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);

        Assert.Equal(0, result.LoansConsidered);
        Assert.Equal(0, result.Sent);
    }

    [Fact]
    public async Task The_alert_follows_the_consumers_saved_channel()
    {
        var h = await PortalHarness.CreateAsync();
        h.Customer.PreferredDelivery = DeliveryChannel.Sms;
        await h.Db.SaveChangesAsync();
        await h.Reminders.RunAsync(h.Row(1).DueDate.AddDays(-1), default);
        Assert.Equal(DeliveryChannel.Sms, h.Sender.Sent.Last(s => s.Subject.StartsWith("Payment reminder")).Channel);
        Assert.Equal(DeliveryChannel.Sms, (await Of(h, InboxKind.Reminder)).Single().Channel);

        var post = await PortalHarness.CreateAsync();
        post.Customer.PreferredDelivery = DeliveryChannel.Post;
        await post.Db.SaveChangesAsync();
        var result = await post.Reminders.RunAsync(post.Row(1).DueDate.AddDays(-1), default);

        Assert.Equal(1, result.Sent);
        Assert.DoesNotContain(post.Sender.Sent, s => s.Subject.StartsWith("Payment reminder"));
        Assert.Equal(DeliveryChannel.WebPage, (await Of(post, InboxKind.Reminder)).Single().Channel);
    }

    [Fact]
    public async Task A_failed_send_is_kept_as_failed_does_not_count_and_is_tried_again_next_run()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = h.Row(1).DueDate.AddDays(-1);
        h.Sender.Fail = true;

        var failed = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, failed.Failed);
        Assert.Equal(0, failed.Sent);
        var row = (await Of(h, InboxKind.Reminder)).Single();
        Assert.Equal(InboxStatus.Failed, row.Status);
        Assert.Null(row.DeliveredAt);

        h.Sender.Fail = false;
        var retry = await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(1, retry.Sent);
        Assert.Equal(2, (await Of(h, InboxKind.Reminder)).Count);
    }

    [Fact]
    public async Task A_run_for_a_chosen_date_stamps_the_messages_on_that_date_and_the_run_is_audited()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = h.Row(1).DueDate.AddDays(-2);

        await h.Reminders.RunAsync(asOf, default);

        Assert.Equal(asOf, DateOnly.FromDateTime((await Of(h, InboxKind.Reminder)).Single().CreatedAt));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Reminders.Run" && a.Details!.Contains(asOf.ToString("yyyy-MM-dd")));
    }
}

public class ComplianceTest18Tests
{
    [Fact]
    public async Task A_consumer_contacted_more_than_the_weekly_limit_is_a_finding()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = TestDb.Today;
        for (var i = 0; i < 4; i++)
            InboxCapture.Add(h.Db, h.Customer, $"Msg {i}", "Body", DeliveryChannel.Email, null, "Reminder", i, null, kind: InboxKind.Marketing, at: asOf.AddDays(-i).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc));
        await h.Db.SaveChangesAsync();

        var findings = await h.Monitor.TestAsync(asOf, default);

        var finding = Assert.Single(findings, f => f.TestId == "T18");
        Assert.Equal($"cap:{h.Customer.Id}", finding.Key);
        Assert.Contains("4 times", finding.Description);
    }

    [Fact]
    public async Task Contacts_exactly_at_the_limit_or_other_message_kinds_are_not_a_finding()
    {
        var h = await PortalHarness.CreateAsync();
        var asOf = TestDb.Today;
        for (var i = 0; i < 3; i++)
            InboxCapture.Add(h.Db, h.Customer, $"Msg {i}", "Body", DeliveryChannel.Email, null, "Reminder", i, null, kind: InboxKind.Reminder, at: asOf.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc));
        for (var i = 0; i < 5; i++)
            InboxCapture.Add(h.Db, h.Customer, $"Doc {i}", "Body", DeliveryChannel.Email, null, "Statement", 100 + i, null, at: asOf.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc));
        await h.Db.SaveChangesAsync();

        Assert.DoesNotContain(await h.Monitor.TestAsync(asOf, default), f => f.TestId == "T18");
    }

    [Fact]
    public async Task A_required_notice_that_was_never_sent_is_a_finding_after_a_day()
    {
        var h = await PortalHarness.CreateAsync();
        InboxCapture.Add(h.Db, h.Customer, "Form 27 notice", "Text", DeliveryChannel.Email, null, "Form27", 1, null, status: InboxStatus.Failed, at: DateTime.UtcNow.AddDays(-3));
        InboxCapture.Add(h.Db, h.Customer, "Fresh notice", "Text", DeliveryChannel.Email, null, "Form27", 2, null, status: InboxStatus.Queued, at: DateTime.UtcNow);
        await h.Db.SaveChangesAsync();

        var findings = (await h.Monitor.TestAsync(TestDb.Today, default)).Where(f => f.TestId == "T18").ToList();

        var finding = Assert.Single(findings);
        Assert.StartsWith("notice:", finding.Key);
        Assert.Contains("Form 27 notice", finding.Description);
    }

    [Fact]
    public async Task A_notice_of_change_that_was_never_delivered_is_a_finding()
    {
        var h = await PortalHarness.CreateAsync();
        var change = (await h.Changes.RequestAsync(h.Loan.Id, ChangeSubject.InterestRate, "Review", h.Loan.MonthlyInterestRatePercent, h.Loan.MonthlyInterestRatePercent + 1m, false, true, default)).Value!;
        Assert.DoesNotContain(await h.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T18");

        change.RequestedAt = DateTime.UtcNow.AddDays(-10);
        await h.Db.SaveChangesAsync();
        var findings = await h.Monitor.TestAsync(TestDb.Today, default);

        Assert.Contains(findings, f => f.TestId == "T18" && f.Key == $"change:{change.Id}");
        await h.Changes.DeliverNoticeAsync(change.Id, default);
        Assert.DoesNotContain(await h.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T18");
    }

    [Fact]
    public async Task A_clean_book_has_no_communication_findings_and_the_test_is_listed()
    {
        var h = await PortalHarness.CreateAsync();

        Assert.DoesNotContain(await h.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T18");
        Assert.Contains(ComplianceMonitor.Tests, t => t.Id == "T18");
    }

    [Fact]
    public async Task The_limit_in_the_parameter_is_the_one_the_test_uses()
    {
        var h = await PortalHarness.CreateAsync();
        await h.SetParameterAsync(ParameterKeys.MaxContactsPerWeek, "1");
        for (var i = 0; i < 2; i++)
            InboxCapture.Add(h.Db, h.Customer, $"Msg {i}", "Body", DeliveryChannel.Email, null, "Reminder", i, null, kind: InboxKind.Reminder, at: DateTime.UtcNow);
        await h.Db.SaveChangesAsync();

        Assert.Contains(await h.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T18");
    }
}

public class RequiredNoticeFailureTests
{
    [Fact]
    public async Task A_required_notice_that_cannot_be_sent_is_kept_as_failed_and_raised_by_the_daily_test()
    {
        var h = await PortalHarness.CreateAsync();
        h.Sender.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Delivery.SendAsync(h.Customer, null, "Form27", 9, "h", "Form 27 notice", "Notice text", false, default));

        var failed = await h.Db.InboxMessages.SingleAsync(m => m.DocumentType == "Form27");
        Assert.Equal(InboxStatus.Failed, failed.Status);
        Assert.True(failed.IsRequiredNotice);
        Assert.Null(failed.DeliveredAt);
        Assert.Contains("provider failed", failed.Proof);
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Delivery.RequiredNoticeFailed");
        Assert.DoesNotContain(h.Db.DeliveryRecords, d => d.DocumentType == "Form27");

        failed.CreatedAt = DateTime.UtcNow.AddDays(-2);
        await h.Db.SaveChangesAsync();
        Assert.Contains(await h.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T18" && f.Key == $"notice:{failed.Id}");
    }

    [Fact]
    public async Task An_ordinary_document_that_cannot_be_sent_still_fails_without_a_failed_inbox_row()
    {
        var h = await PortalHarness.CreateAsync();
        var before = await h.Db.InboxMessages.CountAsync();
        h.Sender.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Delivery.SendAsync(h.Customer, null, "Statement", 9, "h", "Statement", "Text", false, default));

        Assert.Equal(before, await h.Db.InboxMessages.CountAsync());
    }
}

public class CommunicationsControllerTests
{
    [Fact]
    public async Task Staff_can_run_the_reminders_for_a_date_and_see_what_was_blocked()
    {
        var h = await PortalHarness.CreateAsync(LendingMode.Production);
        var controller = new CommunicationsController(h.Reminders, h.Db, new FakeAccess(true)).WithContext();

        var run = (ReminderRunResult)((Microsoft.AspNetCore.Mvc.OkObjectResult)await controller.Run(new RunRemindersRequest(h.Row(1).DueDate.AddDays(-1)), default)).Value!;
        var blocked = (List<MessageBlockView>)((Microsoft.AspNetCore.Mvc.OkObjectResult)await controller.Blocked(100, default)).Value!;

        Assert.Equal(1, run.Blocked);
        Assert.Single(blocked);
        Assert.Contains("no approved template", blocked[0].Reason);
    }

    [Fact]
    public async Task The_staff_message_history_shows_the_times_but_not_the_message_text_and_is_closed_to_other_consumers()
    {
        var h = await PortalHarness.CreateAsync();
        var staff = new CommunicationsController(h.Reminders, h.Db, new FakeAccess(true)).WithContext();
        var other = await h.OtherAsync();
        var applicant = new CommunicationsController(h.Reminders, h.Db, new FakeAccess(false, other.Id)).WithContext();

        var ok = (Microsoft.AspNetCore.Mvc.OkObjectResult)await staff.Messages(h.Customer.Id, default);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);

        Assert.Contains("deliveredAt", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"Body\"", json);
        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await applicant.Messages(h.Customer.Id, default));
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "InboxMessage.Viewed");
    }

    [Fact]
    public void The_run_endpoint_is_for_servicing_staff_and_the_controller_for_staff()
    {
        var method = typeof(CommunicationsController).GetMethod(nameof(CommunicationsController.Run))!;

        Assert.Equal(Roles.Servicing, method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles);
        Assert.Equal(Roles.Staff, typeof(CommunicationsController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles);
    }
}
