using System.Security.Claims;
using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class AuditorAccessTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Access_ends_on_the_end_date()
    {
        Assert.Null(AuditorAccess.Check(null, Now));
        Assert.Null(AuditorAccess.Check(Now.AddMinutes(1), Now));
        Assert.NotNull(AuditorAccess.Check(Now, Now));
        Assert.NotNull(AuditorAccess.Check(Now.AddDays(-1), Now));
    }

    [Fact]
    public void An_auditor_needs_an_end_date_that_is_not_too_far_away()
    {
        Assert.NotNull(AuditorAccess.ValidateGrant(UserRole.Auditor, null, Now, 90));
        Assert.NotNull(AuditorAccess.ValidateGrant(UserRole.Auditor, Now.AddDays(-1), Now, 90));
        Assert.NotNull(AuditorAccess.ValidateGrant(UserRole.Auditor, Now.AddDays(91), Now, 90));
        Assert.Null(AuditorAccess.ValidateGrant(UserRole.Auditor, Now.AddDays(90), Now, 90));
    }

    [Fact]
    public void Other_staff_may_have_an_end_date_but_applicants_may_not()
    {
        Assert.Null(AuditorAccess.ValidateGrant(UserRole.Finance, null, Now, 90));
        Assert.Null(AuditorAccess.ValidateGrant(UserRole.Finance, Now.AddDays(400), Now, 90));
        Assert.NotNull(AuditorAccess.ValidateGrant(UserRole.Finance, Now.AddDays(-1), Now, 90));
        Assert.NotNull(AuditorAccess.ValidateGrant(UserRole.Applicant, null, Now, 90));
    }

    [Fact]
    public void A_token_never_outlives_the_access_period()
    {
        Assert.Equal(Now.AddMinutes(10), AuditorAccess.CapExpiry(Now.AddMinutes(60), Now.AddMinutes(10)));
        Assert.Equal(Now.AddMinutes(60), AuditorAccess.CapExpiry(Now.AddMinutes(60), Now.AddDays(5)));
        Assert.Equal(Now.AddMinutes(60), AuditorAccess.CapExpiry(Now.AddMinutes(60), null));

        var tokens = new TokenService(Options.Create(new JwtOptions { Key = new string('k', 40), ExpiryMinutes = 60 }));
        var (_, expires) = tokens.CreateToken(new AppUser { Id = 3, Username = "aud", Role = UserRole.Auditor, AccessExpiresAt = DateTime.UtcNow.AddMinutes(5) });
        Assert.True(expires < DateTime.UtcNow.AddMinutes(6));
    }

    private static DefaultHttpContext Context(string method, string? role)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = "/api/customers/5";
        context.Request.QueryString = new QueryString("?x=1");
        if (role is not null)
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", role), new Claim("unique_name", "aud")], "test", "unique_name", "role"));
        return context;
    }

    [Fact]
    public async Task Every_auditor_read_is_logged_and_the_request_goes_on()
    {
        var db = TestDb.Create(new TestUser(9, "aud"));
        var called = false;

        await new AuditorMiddleware(_ => { called = true; return Task.CompletedTask; }).InvokeAsync(Context("GET", Roles.Auditor), db);

        var log = await db.AuditLogs.SingleAsync();
        Assert.True(called);
        Assert.Equal("Auditor.Read", log.Action);
        Assert.True(log.IsRead);
        Assert.Equal("aud", log.Username);
        Assert.Contains("GET /api/customers/5?x=1", log.Details);
    }

    [Fact]
    public async Task An_auditor_cannot_change_anything_and_the_attempt_is_logged()
    {
        var db = TestDb.Create(new TestUser(9, "aud"));
        var called = false;
        var context = Context("POST", Roles.Auditor);

        await new AuditorMiddleware(_ => { called = true; return Task.CompletedTask; }).InvokeAsync(context, db);

        Assert.False(called);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.Equal("Auditor.ChangeRefused", (await db.AuditLogs.SingleAsync()).Action);
    }

    [Fact]
    public async Task Other_roles_are_not_touched_by_the_auditor_rules()
    {
        var db = TestDb.Create();
        var called = false;

        await new AuditorMiddleware(_ => { called = true; return Task.CompletedTask; }).InvokeAsync(Context("POST", Roles.Finance), db);

        Assert.True(called);
        Assert.Empty(db.AuditLogs);
    }
}

public class SigningPlaceRuleTests
{
    [Fact]
    public void An_electronic_signature_defaults_to_remote()
    {
        var r = SigningPlaceRules.Evaluate(null, null, null, false, true);
        Assert.Null(r.Error);
        Assert.Equal(SigningPlace.Remote, r.Place);
    }

    [Fact]
    public void A_signature_in_person_must_say_where_and_cannot_be_remote()
    {
        Assert.Equal(422, SigningPlaceRules.Evaluate(null, "Durban branch", null, true, false).Status);
        Assert.NotNull(SigningPlaceRules.Evaluate(SigningPlace.Remote, "Durban branch", null, true, false).Error);
        Assert.Null(SigningPlaceRules.Evaluate(SigningPlace.Branch, "Durban branch", null, true, false).Error);
    }

    [Theory]
    [InlineData(SigningPlace.PrivateDwelling)]
    [InlineData(SigningPlace.Workplace)]
    public void A_private_dwelling_or_workplace_is_blocked_without_a_recorded_exception(SigningPlace place)
    {
        Assert.NotNull(SigningPlaceRules.Evaluate(place, "Customer's place", null, true, false).Error);
        Assert.NotNull(SigningPlaceRules.Evaluate(place, "Customer's place", "too short", true, false).Error);
    }

    [Fact]
    public void A_staff_member_can_record_a_visit_the_consumer_arranged()
    {
        var r = SigningPlaceRules.Evaluate(SigningPlace.PrivateDwelling, "Customer's house", "Consumer asked for the visit on 2 March", true, false);

        Assert.Null(r.Error);
        Assert.True(r.ExceptionUsed);
    }

    [Fact]
    public void A_consumer_cannot_record_the_exception_themselves()
    {
        Assert.NotNull(SigningPlaceRules.Evaluate(SigningPlace.PrivateDwelling, null, "I asked them to come to my house", false, true).Error);
    }

    [Fact]
    public void Free_text_cannot_hide_a_home_visit()
    {
        Assert.NotNull(SigningPlaceRules.Evaluate(SigningPlace.Branch, "At the customer's home", null, true, false).Error);
    }
}

public class SigningPlaceServiceTests
{
    [Fact]
    public async Task A_home_signing_is_refused_without_an_exception_and_recorded_with_one()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();

        var refused = await h.Contracting.SignAsync(agreement,
            new SignRequest("InPersonSimple", "Customer's house, Durban", "Tablet", null, true, "Thandi Nkosi", SigningPlace.PrivateDwelling), default);
        Assert.Equal(422, refused.Status);
        Assert.Equal(AgreementStatus.AwaitingSignature, agreement.Status);

        var allowed = await h.Contracting.SignAsync(agreement,
            new SignRequest("InPersonSimple", "Customer's house, Durban", "Tablet", null, true, "Thandi Nkosi", SigningPlace.PrivateDwelling, "Consumer asked for the visit on 2 March 2026"), default);

        Assert.True(allowed.Ok, allowed.Error);
        Assert.Equal(SigningPlace.PrivateDwelling, agreement.SigningPlace);
        Assert.Equal("officer", agreement.SigningExceptionBy);
        Assert.Contains("Consumer asked", agreement.SigningExceptionReason);
        Assert.Equal(ApplicationChannel.Staff, agreement.OriginationChannel);
    }

    [Fact]
    public async Task The_place_and_channel_are_recorded_on_every_signed_agreement()
    {
        var branch = new OriginationHarness();
        var inBranch = await branch.ApprovedToAgreementAsync();
        Assert.True((await branch.Contracting.SignAsync(inBranch,
            new SignRequest("InPersonSimple", "Durban branch", "Tablet", null, true, "Thandi Nkosi", SigningPlace.Branch), default)).Ok);
        Assert.Equal(SigningPlace.Branch, inBranch.SigningPlace);
        Assert.Equal("Durban branch", inBranch.SigningLocation);
        Assert.Null(inBranch.SigningExceptionReason);

        var remote = new OriginationHarness();
        var online = await remote.ApprovedToAgreementAsync();
        Assert.True((await remote.Contracting.SignAsync(online, new SignRequest("AdvancedElectronic", null, "Chrome", "1.2.3.4", false, "Thandi Nkosi"), default)).Ok);
        Assert.Equal(SigningPlace.Remote, online.SigningPlace);
        Assert.Equal(ApplicationChannel.Staff, online.OriginationChannel);
    }
}

public class WriteOnceTests
{
    private static async Task<(ServicingHarness S, CommunicationItem Item, CommunicationSend Send)> SentAsync()
    {
        var s = await ServicingHarness.CreateAsync();
        var author = new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(7, "author"));
        var approver = new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(8, "approver"));
        var item = (await author.CreateAsync(CommunicationKind.Advertisement, "Offer", "Rates from {{FirstLoanRate}}%", s.H.Product.Id, "Email", default)).Value!;
        await approver.ApproveAsync(item.Id, default);
        var send = (await approver.SendAsync(item.Id, [s.Loan.CustomerId], default)).Value!.Single();
        return (s, item, send);
    }

    [Fact]
    public async Task A_sent_message_cannot_be_edited()
    {
        var (s, _, send) = await SentAsync();

        send.RenderedText = "Something else";

        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_sent_message_cannot_be_deleted()
    {
        var (s, _, send) = await SentAsync();

        s.Db.CommunicationSends.Remove(send);

        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task An_approved_advertisement_cannot_be_reworded()
    {
        var (s, item, _) = await SentAsync();

        item.Body = "Borrow now";

        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_text_and_hash_of_an_agreement_and_quotation_cannot_change()
    {
        var s = await ServicingHarness.CreateAsync();
        var agreement = await s.Db.CreditAgreements.FirstAsync();
        agreement.DocumentText += " extra clause";
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
        s.Db.ChangeTracker.Clear();

        var quotation = await s.Db.Quotations.FirstAsync();
        quotation.DocumentHash = "0000";
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_status_change_on_an_agreement_is_still_allowed()
    {
        var s = await ServicingHarness.CreateAsync();
        var quotation = await s.Db.Quotations.FirstAsync();

        quotation.DeliveredAt = DateTime.UtcNow;

        Assert.True(await s.Db.SaveChangesAsync() > 0);
    }

    [Fact]
    public async Task A_decision_record_cannot_be_changed_or_deleted()
    {
        var s = await ServicingHarness.CreateAsync();
        var decision = await s.Db.DecisionRecords.FirstAsync();

        decision.Reason = "Changed my mind";
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
        s.Db.ChangeTracker.Clear();

        s.Db.DecisionRecords.Remove(await s.Db.DecisionRecords.FirstAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_integrity_check_finds_a_message_that_does_not_match_its_hash_and_the_monitor_reports_it()
    {
        var s = await ServicingHarness.CreateAsync();
        Assert.Empty(await new RecordIntegrityService(s.Db).VerifyAsync(default));

        s.Db.CommunicationSends.Add(new CommunicationSend
        {
            CommunicationItemId = 1, CustomerId = s.Loan.CustomerId, Channel = "Email", Audience = "x", RenderedText = "Altered text", TextHash = Hashing.Sha("Original text"), SentBy = "x"
        });
        await s.Db.SaveChangesAsync();

        var failures = await new RecordIntegrityService(s.Db).VerifyAsync(default);
        var findings = await s.Monitor.TestAsync(TestDb.Today, default);

        Assert.Single(failures);
        Assert.Equal("Communication", failures[0].Record);
        Assert.Contains(findings, f => f.TestId == "T15" && f.Severity == Severity.Critical);
    }
}

public class OptOutReportTests
{
    private static readonly DateTime T0 = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);

    private static CommunicationSend Send(int id, int hoursAfter, bool blocked = false, string channel = "Email") => new()
    {
        Id = id, CustomerId = 1, Channel = channel, SentAt = T0.AddHours(hoursAfter), Blocked = blocked
    };

    [Fact]
    public void Only_a_message_sent_after_the_choice_is_a_breach()
    {
        MarketingPreference[] history =
        [
            new() { Id = 1, CustomerId = 1, ChosenAt = T0 },
            new() { Id = 2, CustomerId = 1, ChosenAt = T0.AddHours(2), OptOutMassMessages = true }
        ];
        (CommunicationSend, CommunicationKind)[] sends =
        [
            (Send(1, 1), CommunicationKind.Advertisement),
            (Send(2, 3), CommunicationKind.Advertisement),
            (Send(3, 3, blocked: true), CommunicationKind.Advertisement),
            (Send(4, 3, channel: "Post"), CommunicationKind.Advertisement)
        ];

        var breaches = MarketingBreaches.Find(history, sends, []);

        var breach = Assert.Single(breaches);
        Assert.Equal(2, breach.RecordId);
    }

    [Fact]
    public void Giving_details_to_a_list_buyer_after_opting_out_of_list_sharing_is_a_breach()
    {
        MarketingPreference[] history = [new() { Id = 1, CustomerId = 1, ChosenAt = T0.AddHours(2), OptOutListSharing = true }];
        Disclosure[] disclosures =
        [
            new() { Id = 1, CustomerId = 1, At = T0.AddHours(1), Purpose = "Marketing list", Recipient = "ListCo" },
            new() { Id = 2, CustomerId = 1, At = T0.AddHours(3), Purpose = "Marketing list", Recipient = "ListCo" },
            new() { Id = 3, CustomerId = 1, At = T0.AddHours(3), Purpose = "Credit bureau reporting", Recipient = "Bureau" }
        ];

        var breaches = MarketingBreaches.Find(history, [], disclosures);

        var breach = Assert.Single(breaches);
        Assert.Equal("Disclosure", breach.Kind);
        Assert.Equal(2, breach.RecordId);
    }

    [Fact]
    public async Task The_report_lists_opt_outs_blocked_sends_and_breaches_and_the_monitor_flags_the_breach()
    {
        var s = await ServicingHarness.CreateAsync();
        var marketing = new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(8, "approver"));
        var item = (await new MarketingService(s.Db, s.Parameters, new MockMessageSender(), new TestUser(7, "a")).CreateAsync(
            CommunicationKind.Advertisement, "Offer", "Rates from {{FirstLoanRate}}%", s.H.Product.Id, "Email", default)).Value!;
        await marketing.ApproveAsync(item.Id, default);

        await marketing.SavePreferenceAsync(s.Loan.CustomerId, false, true, true, false, "Staff", default);
        await marketing.SendAsync(item.Id, [s.Loan.CustomerId], default);

        var clean = await marketing.OptOutReportAsync(default);
        Assert.Equal(1, clean.CustomersWithChoices);
        Assert.Equal(1, clean.MassMessages);
        Assert.Equal(1, clean.BlockedSends);
        Assert.Empty(clean.Breaches);
        Assert.Single(clean.OptOuts);

        // A message that went out anyway, as if a campaign tool had skipped the register.
        s.Db.CommunicationSends.Add(new CommunicationSend
        {
            CommunicationItemId = item.Id, CustomerId = s.Loan.CustomerId, Channel = "Email", Audience = "x", RenderedText = "t", TextHash = Hashing.Sha("t"),
            SentAt = DateTime.UtcNow.AddMinutes(1), SentBy = "tool"
        });
        await s.Db.SaveChangesAsync();

        var report = await marketing.OptOutReportAsync(default);
        var findings = await s.Monitor.TestAsync(TestDb.Today, default);

        Assert.Single(report.Breaches);
        Assert.Contains(findings, f => f.TestId == "T16");
    }
}

public class ExportTests
{
    [Fact]
    public void A_purpose_must_come_from_the_list()
    {
        Assert.Equal("Regulatory inspection", ExportPurposes.Normalise(" regulatory inspection "));
        Assert.Null(ExportPurposes.Normalise(null));
        Assert.Null(ExportPurposes.Normalise("curiosity"));
        Assert.NotNull(ExtractService.PurposeError("curiosity"));
        Assert.Null(ExtractService.PurposeError("Internal audit"));
    }

    [Fact]
    public void A_spreadsheet_cannot_be_made_to_run_a_formula()
    {
        Assert.Equal("'=SUM(A1)", Csv.Cell("=SUM(A1)"));
        Assert.Equal("'@cmd", Csv.Cell("@cmd"));
        Assert.Equal("-12.50", Csv.Cell(-12.5m));
        Assert.Equal("\"a,\"\"b\"\"\"", Csv.Cell("a,\"b\""));
        Assert.Equal("2026-03-01", Csv.Cell(new DateOnly(2026, 3, 1)));
        Assert.Equal("Branch", Csv.Cell(SigningPlace.Branch));
    }

    [Fact]
    public async Task An_export_without_a_purpose_is_refused_and_one_with_a_purpose_is_registered()
    {
        var s = await ServicingHarness.CreateAsync();
        var extracts = new ExtractService(s.Db, s.User);

        Assert.Equal(422, (await extracts.AgreementsAsync(null, null, null, default)).Status);
        Assert.Equal(422, (await extracts.LoanFileAsync(s.Loan.Id, "just looking", default)).Status);
        Assert.Empty(s.Db.ExportRecords);

        var file = await extracts.AgreementsAsync("Internal audit", null, null, default);

        Assert.True(file.Ok, file.Error);
        var record = await s.Db.ExportRecords.SingleAsync();
        Assert.Equal("Internal audit", record.Purpose);
        Assert.Equal(file.Value!.Hash, record.ContentHash);
        Assert.Equal("officer", record.ExportedBy);
        Assert.Contains(await s.Db.AuditLogs.ToListAsync(), a => a.Action == "Export.Created" && a.Reason == "Internal audit");
    }

    [Fact]
    public async Task The_agreements_list_shows_category_rate_fees_dates_and_where_it_was_signed()
    {
        var s = await ServicingHarness.CreateAsync();

        var file = (await new ExtractService(s.Db, s.User).AgreementsAsync("Regulatory inspection", null, null, default)).Value!;
        var lines = System.Text.Encoding.UTF8.GetString(file.Content).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(1, file.Rows);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("AgreementNumber,LoanNumber", lines[0]);
        Assert.Contains("Remote", lines[1]);
        Assert.Contains(s.Loan.LoanNumber, lines[1]);
    }

    [Fact]
    public async Task The_date_filter_leaves_out_agreements_signed_outside_it()
    {
        var s = await ServicingHarness.CreateAsync();
        var extracts = new ExtractService(s.Db, s.User);

        var future = await extracts.AgreementsAsync("Internal audit", TestDb.Today.AddDays(5), null, default);
        var current = await extracts.AgreementsAsync("Internal audit", TestDb.Today.AddDays(-1), TestDb.Today.AddDays(1), default);

        Assert.Equal(0, future.Value!.Rows);
        Assert.Equal(1, current.Value!.Rows);
    }

    [Fact]
    public async Task Declined_applications_are_listed_with_their_reason()
    {
        var h = new OriginationHarness(debtReview: true);
        await h.SubmitAsync();

        var file = (await new ExtractService(h.Db, new TestUser(7, "officer")).DeclinedAsync("Regulatory inspection", null, null, default)).Value!;

        Assert.Equal(1, file.Rows);
        Assert.Contains("DEBT_REVIEW_ACTIVE", System.Text.Encoding.UTF8.GetString(file.Content));
    }

    [Fact]
    public async Task Default_notices_are_listed_with_and_without_proof_of_delivery()
    {
        var s = await ServicingHarness.CreateAsync(3);
        await s.Collections.DetectDefaultsAsync(TestDb.Today, default);
        await s.Collections.SetNoticePreferenceAsync(s.Loan.CustomerId, Section129Delivery.RegisteredMail, null, default);
        var notice = (await s.Collections.CreateNoticeAsync(s.Loan.Id, default)).Value!;
        var extracts = new ExtractService(s.Db, s.User);

        var before = System.Text.Encoding.UTF8.GetString((await extracts.DefaultNoticesAsync("Regulatory inspection", null, null, default)).Value!.Content);
        await s.Collections.RecordDeliveryAsync(notice.Id, "RR123", "Post office confirmation 55", null, null, TestDb.Today.AddDays(-20), default);
        var after = System.Text.Encoding.UTF8.GetString((await extracts.DefaultNoticesAsync("Regulatory inspection", null, null, default)).Value!.Content);

        Assert.Contains(",false,", before.Split('\n')[1]);
        Assert.Contains(",true,", after.Split('\n')[1]);
        Assert.Contains("RR123", after);
    }

    [Fact]
    public async Task The_loan_file_is_one_indexed_package_whose_hashes_can_be_checked()
    {
        var s = await ServicingHarness.CreateAsync();
        await s.Statements.GenerateAsync(s.Loan.Id, s.Loan.DisbursementDate, s.Loan.DisbursementDate.AddMonths(1).AddDays(-1), false, default);

        var file = (await new ExtractService(s.Db, s.User).LoanFileAsync(s.Loan.Id, "Regulatory inspection", default)).Value!;
        using var doc = JsonDocument.Parse(file.Content);
        var root = doc.RootElement;
        var index = root.GetProperty("index").EnumerateArray().ToList();
        var sections = root.GetProperty("sections");

        Assert.Equal(s.Loan.LoanNumber, root.GetProperty("loanNumber").GetString());
        Assert.Equal("Regulatory inspection", root.GetProperty("purpose").GetString());
        foreach (var name in new[] { "application", "assessments", "decisions", "quotations", "agreements", "insurance", "ledger", "statements", "defaultNotices", "communicationsSent", "paymentAuthorisations", "disputes", "complaints", "legalOrders", "audit" })
            Assert.Contains(index, i => i.GetProperty("section").GetString() == name);

        // Every section hash is the SHA-256 of the section text exactly as it appears in the file.
        foreach (var entry in index)
        {
            var name = entry.GetProperty("section").GetString()!;
            Assert.Equal(entry.GetProperty("sha256").GetString(), Hashing.Sha(sections.GetProperty(name).GetRawText()));
        }
        var package = Hashing.Sha(string.Join("|", index.Select(i => $"{i.GetProperty("section").GetString()}:{i.GetProperty("sha256").GetString()}")));
        Assert.Equal(package, root.GetProperty("packageSha256").GetString());

        Assert.Equal(1, index.Single(i => i.GetProperty("section").GetString() == "statements").GetProperty("records").GetInt32());
        Assert.EndsWith(".json", file.FileName);
        Assert.Equal("Loan file", (await s.Db.ExportRecords.SingleAsync()).Kind);
    }
}

public class CertificateTests
{
    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A];

    [Fact]
    public void Only_a_real_pdf_or_image_is_accepted()
    {
        Assert.Null(CertificateService.FileError("application/pdf", Pdf));
        Assert.Null(CertificateService.FileError("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]));
        Assert.Null(CertificateService.FileError("image/jpeg", [0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.NotNull(CertificateService.FileError("application/pdf", [0x4D, 0x5A, 0x90, 0x00, 0x03]));
        Assert.NotNull(CertificateService.FileError("text/html", Pdf));
        Assert.NotNull(CertificateService.FileError("application/pdf", []));
        Assert.NotNull(CertificateService.FileError("application/pdf", new byte[CertificateService.MaxBytes + 1]));
    }

    [Fact]
    public void The_reminder_is_due_until_confirmed_and_again_after_the_period_or_a_new_certificate()
    {
        var today = new DateOnly(2026, 6, 1);
        var never = new Premises { IsActive = true };
        var fresh = new Premises { IsActive = true, DisplayConfirmedOn = today.AddDays(-10), CertificateId = 5 };
        var stale = new Premises { IsActive = true, DisplayConfirmedOn = today.AddDays(-91), CertificateId = 5 };

        Assert.True(CertificateDisplay.ReminderDue(never, 5, today, 90));
        Assert.False(CertificateDisplay.ReminderDue(fresh, 5, today, 90));
        Assert.True(CertificateDisplay.ReminderDue(stale, 5, today, 90));
        Assert.True(CertificateDisplay.ReminderDue(fresh, 6, today, 90));
        Assert.False(CertificateDisplay.ReminderDue(new Premises { IsActive = false }, 5, today, 90));
    }

    [Fact]
    public async Task The_certificate_is_stored_and_display_is_confirmed_per_premises()
    {
        var s = await ServicingHarness.CreateAsync();
        var service = new CertificateService(s.Db, s.Parameters, s.User);

        Assert.False((await service.ConfirmDisplayAsync(1, default)).Ok);
        var upload = await service.UploadAsync("cert.pdf", "application/pdf", Pdf, default);
        Assert.True(upload.Ok, upload.Error);
        Assert.Equal("NCRCP9999", upload.Value!.RegistrationNumber);

        var premises = (await service.AddPremisesAsync("Durban branch", "10 Church Street, Durban", default)).Value!;
        var before = (await service.PremisesAsync(default)).Single();
        Assert.True(before.ReminderDue);
        Assert.Contains("Durban branch", before.Reminder);

        Assert.True((await service.ConfirmDisplayAsync(premises.Id, default)).Ok);
        Assert.False((await service.PremisesAsync(default)).Single().ReminderDue);

        // A replacement certificate brings the reminder back, and the earlier file is kept.
        await service.UploadAsync("cert2.pdf", "application/pdf", [.. Pdf, 0x01], default);
        Assert.True((await service.PremisesAsync(default)).Single().ReminderDue);
        Assert.Equal(2, await s.Db.RegistrationCertificates.CountAsync());
    }

    [Fact]
    public async Task A_stored_certificate_cannot_be_edited()
    {
        var s = await ServicingHarness.CreateAsync();
        var certificate = (await new CertificateService(s.Db, s.Parameters, s.User).UploadAsync("cert.pdf", "application/pdf", Pdf, default)).Value!;

        certificate.FileName = "other.pdf";

        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_monitor_flags_a_missing_certificate_and_an_unconfirmed_display()
    {
        var s = await ServicingHarness.CreateAsync();
        var service = new CertificateService(s.Db, s.Parameters, s.User);

        Assert.Contains(await s.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T17" && f.Key == "certificate");

        await service.UploadAsync("cert.pdf", "application/pdf", Pdf, default);
        var premises = (await service.AddPremisesAsync("Durban branch", "10 Church Street", default)).Value!;
        var unconfirmed = await s.Monitor.TestAsync(TestDb.Today, default);
        Assert.DoesNotContain(unconfirmed, f => f.Key == "certificate");
        Assert.Contains(unconfirmed, f => f.TestId == "T17" && f.Key == $"premises:{premises.Id}");

        await service.ConfirmDisplayAsync(premises.Id, default);
        Assert.DoesNotContain(await s.Monitor.TestAsync(TestDb.Today, default), f => f.TestId == "T17");
    }
}
