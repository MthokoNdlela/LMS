using System.Reflection;
using System.Text.RegularExpressions;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class MaskedAccess : IAccess
{
    public bool IsStaff => true;
    public bool IsInRole(string role) => true;
    public bool SeesFullIdentity => false;
    public int? UserId => 7;
    public Task<int?> CustomerIdAsync(CancellationToken ct) => Task.FromResult<int?>(null);
    public Task<bool> CanAccessCustomerAsync(int id, CancellationToken ct) => Task.FromResult(true);
}

public class SupportHarness
{
    public PortalHarness H { get; private set; } = null!;
    public SupportService Support { get; private set; } = null!;
    public RecordingSender Codes => H.P.OtpSender;
    public AppUser Account => H.User;
    public Customer Customer => H.Customer;

    public static async Task<SupportHarness> CreateAsync(IAccess? access = null)
    {
        var h = await PortalHarness.CreateAsync();
        var consumers = new ConsumerService(h.Db, h.P.Otp, new MockIdentityVerifier(), h.P.Gate, h.S.User);
        return new SupportHarness
        {
            H = h,
            Support = new SupportService(h.Db, access ?? new FakeAccess(true), h.S.User, consumers, h.Requests, h.S.Days, h.S.Parameters)
        };
    }
}

public class SupportSearchTests
{
    [Fact]
    public async Task Staff_find_a_customer_by_name_email_phone_or_identity_number_and_the_identity_number_is_masked_for_roles_that_may_not_see_it()
    {
        var s = await SupportHarness.CreateAsync(new MaskedAccess());
        var c = s.Customer;
        c.FirstName = "Thandi";
        c.LastName = "Nkosi";
        c.Email = "thandi@example.com";
        c.Phone = "0821234567";
        await s.H.Db.SaveChangesAsync();

        foreach (var query in new[] { "Nkosi", "thandi nkosi", "thandi@example", "082 123 4567", c.NationalIdNumber })
        {
            var found = await s.Support.SearchAsync(query, default);
            Assert.True(found.Ok, $"{query}: {found.Error}");
            var row = Assert.Single(found.Value!, r => r.CustomerId == c.Id);
            Assert.DoesNotContain(c.NationalIdNumber, row.IdNumber);
            Assert.EndsWith(c.NationalIdNumber[^4..], row.IdNumber);
            Assert.True(row.HasAccount);
            Assert.DoesNotContain("0821234567", row.Mobile);
        }
    }

    [Fact]
    public async Task Roles_that_may_see_the_full_identity_number_see_it()
    {
        var s = await SupportHarness.CreateAsync();
        var found = await s.Support.SearchAsync("Nkosi", default);
        s.Customer.LastName = "Nkosi";
        await s.H.Db.SaveChangesAsync();

        found = await s.Support.SearchAsync("Nkosi", default);

        Assert.Equal(s.Customer.NationalIdNumber, found.Value!.Single(r => r.CustomerId == s.Customer.Id).IdNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("  x ")]
    public async Task A_search_needs_at_least_three_characters(string query)
    {
        var s = await SupportHarness.CreateAsync();
        Assert.Equal(422, (await s.Support.SearchAsync(query, default)).Status);
    }

    [Fact]
    public async Task The_search_is_logged_without_the_text_that_was_typed()
    {
        var s = await SupportHarness.CreateAsync();

        await s.Support.SearchAsync("Zanele Mokoena", default);

        var entry = s.H.Db.AuditLogs.Single(a => a.Action == "Support.Searched");
        Assert.True(entry.IsRead);
        Assert.DoesNotContain("Zanele", entry.Details);
        Assert.Contains("name", entry.Details);
    }
}

public class SupportOverviewTests
{
    [Fact]
    public async Task The_overview_shows_the_account_journey_documents_loans_bank_messages_requests_and_flags_and_logs_the_view()
    {
        var s = await SupportHarness.CreateAsync();
        var db = s.H.Db;
        s.Account.LastSignInAt = DateTime.UtcNow.AddDays(-2);
        db.LoanApplications.Add(new LoanApplication
        {
            ApplicationNumber = "APP-D1", CustomerId = s.Customer.Id, LoanProductId = s.H.S.H.Product.Id, RequestedAmount = 900m, TermMonths = 2, Status = ApplicationStatus.Draft,
            LastStep = 3, Channel = ApplicationChannel.Website, LastSavedAt = DateTime.UtcNow.AddDays(-1)
        });
        var doc = new CustomerDocument { CustomerId = s.Customer.Id, Type = DocumentType.Payslip, FileName = "p.pdf", StorageReference = "x" };
        db.CustomerDocuments.Add(doc);
        db.BankAccounts.Add(new BankAccount { CustomerId = s.Customer.Id, BankName = "Bank", BranchCode = "250655", HolderName = "T", AccountMasked = "****4321", AccountToken = "T", Status = BankVerificationStatus.Verified });
        await db.SaveChangesAsync();
        db.DocumentFlags.Add(new DocumentFlag { CustomerId = s.Customer.Id, CustomerDocumentId = doc.Id, Code = "EDITING_SOFTWARE", Detail = "Edited" });
        db.FraudFlags.Add(new FraudFlag { CustomerId = s.Customer.Id, Code = "FR02_SHARED_PHONE", Signal = "SharedPhoneNumber", Detail = "Shared", Trigger = "Submit" });
        await db.SaveChangesAsync();

        var overview = (await s.Support.OverviewAsync(s.Customer.Id, default)).Value!;

        Assert.Equal(s.Customer.Id, overview.CustomerId);
        Assert.True(overview.Account.EmailVerified && overview.Account.MobileVerified);
        Assert.False(overview.Account.Locked);
        Assert.NotNull(overview.Account.LastSignInAt);
        var draft = overview.Applications.Single(a => a.Number == "APP-D1");
        Assert.Equal(3, draft.LastStep);
        Assert.Equal("Income and expenses", draft.StepName);
        Assert.Contains("step 3 of 6", draft.Stage);
        Assert.Contains(overview.Documents, d => d.Id == doc.Id && d.OpenFlags == 1);
        Assert.Single(overview.Loans);
        Assert.Equal("Verified", overview.Bank!.Status);
        Assert.NotEmpty(overview.Messages);
        Assert.Contains(overview.Flags, f => f.Kind == "Fraud" && f.Code == "FR02_SHARED_PHONE");
        Assert.Contains(overview.Flags, f => f.Kind == "Document");
        var view = s.H.Db.AuditLogs.Single(a => a.Action == "Customer.Viewed");
        Assert.True(view.IsRead);
        Assert.Equal(s.Customer.Id, view.EntityId);
    }

    [Fact]
    public async Task The_inbox_history_has_times_and_kinds_but_no_message_text()
    {
        var overviewType = typeof(SupportMessageRow);
        Assert.DoesNotContain(overviewType.GetProperties(), p => p.Name is "Body" or "Subject" or "Text");

        var s = await SupportHarness.CreateAsync();
        var overview = (await s.Support.OverviewAsync(s.Customer.Id, default)).Value!;
        var json = System.Text.Json.JsonSerializer.Serialize(overview.Messages);
        var bodies = await s.H.Db.InboxMessages.Select(m => m.Body).ToListAsync();
        Assert.All(bodies, b => Assert.DoesNotContain(b, json));
    }

    [Fact]
    public async Task An_unknown_customer_is_not_found()
    {
        var s = await SupportHarness.CreateAsync();
        Assert.Equal(404, (await s.Support.OverviewAsync(99999, default)).Status);
    }

    [Fact]
    public async Task A_locked_account_shows_as_locked_with_the_time()
    {
        var s = await SupportHarness.CreateAsync();
        s.Account.LockedUntil = DateTime.UtcNow.AddMinutes(10);
        s.Account.FailedSignIns = 5;
        await s.H.Db.SaveChangesAsync();

        var account = (await s.Support.OverviewAsync(s.Customer.Id, default)).Value!.Account;

        Assert.True(account.Locked);
        Assert.Equal(5, account.FailedSignIns);
    }
}

public class SupportActionTests
{
    private const string Reason = "Customer phoned and was verified by questions.";

    private static IEnumerable<AuditLog> Audits(SupportHarness s, string action) => s.H.Db.AuditLogs.Where(a => a.Action == action).AsEnumerable();

    [Fact]
    public async Task Unlocking_needs_a_reason_works_only_on_a_locked_account_and_is_audited_under_the_staff_member()
    {
        var s = await SupportHarness.CreateAsync();
        Assert.Equal(409, (await s.Support.UnlockAsync(s.Customer.Id, Reason, default)).Status);

        s.Account.LockedUntil = DateTime.UtcNow.AddMinutes(20);
        s.Account.FailedSignIns = 5;
        await s.H.Db.SaveChangesAsync();
        Assert.Equal(422, (await s.Support.UnlockAsync(s.Customer.Id, "no", default)).Status);
        Assert.NotNull(s.Account.LockedUntil);

        var result = await s.Support.UnlockAsync(s.Customer.Id, Reason, default);

        Assert.True(result.Ok, result.Error);
        Assert.Null(s.Account.LockedUntil);
        Assert.Equal(0, s.Account.FailedSignIns);
        var entry = Assert.Single(Audits(s, "Support.AccountUnlocked"));
        Assert.Equal(Reason, entry.Reason);
        Assert.Equal("officer", entry.Username);
    }

    [Fact]
    public async Task A_resent_verification_code_goes_to_the_customer_and_is_never_shown_to_staff()
    {
        var s = await SupportHarness.CreateAsync();
        s.Account.PhoneVerifiedAt = null;
        await s.H.Db.SaveChangesAsync();
        var before = s.Codes.Sent.Count;

        var result = await s.Support.ResendVerificationAsync(s.Customer.Id, true, Reason, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(before + 1, s.Codes.Sent.Count);
        Assert.Equal(DeliveryChannel.Sms, s.Codes.Sent.Last().Channel);
        Assert.DoesNotMatch(new Regex(@"\d{6}"), result.Value!.Message);
        Assert.Contains(s.Codes.LastCode(), s.Codes.Sent.Last().Body);
        Assert.Equal(Reason, Assert.Single(Audits(s, "Support.VerificationResent")).Reason);
    }

    [Fact]
    public async Task A_resend_is_refused_without_a_reason_and_for_a_detail_that_is_already_verified()
    {
        var s = await SupportHarness.CreateAsync();

        Assert.Equal(422, (await s.Support.ResendVerificationAsync(s.Customer.Id, true, "", default)).Status);
        Assert.Equal(409, (await s.Support.ResendVerificationAsync(s.Customer.Id, true, Reason, default)).Status);
        Assert.Empty(Audits(s, "Support.VerificationResent"));
    }

    [Fact]
    public async Task A_recovery_code_is_sent_to_the_customers_own_email_and_staff_never_see_or_set_a_password()
    {
        var s = await SupportHarness.CreateAsync();
        var before = s.Codes.Sent.Count;

        var result = await s.Support.SendRecoveryAsync(s.Customer.Id, Reason, default);

        Assert.True(result.Ok, result.Error);
        Assert.True(s.Codes.Sent.Count > before);
        Assert.Contains(s.Codes.Sent, m => m.Channel == DeliveryChannel.Email && m.Subject.Contains("recovery"));
        Assert.DoesNotMatch(new Regex(@"\d{6}"), result.Value!.Message);
        Assert.Equal(Reason, Assert.Single(Audits(s, "Support.RecoveryCodeSent")).Reason);
        Assert.Equal(422, (await s.Support.SendRecoveryAsync(s.Customer.Id, " ", default)).Status);
    }

    [Fact]
    public async Task A_support_note_is_written_once_with_a_reason_and_cannot_be_edited_or_deleted()
    {
        var s = await SupportHarness.CreateAsync();
        Assert.Equal(422, (await s.Support.AddNoteAsync(s.Customer.Id, "", Reason, default)).Status);
        Assert.Equal(422, (await s.Support.AddNoteAsync(s.Customer.Id, "Called about the debit order.", "", default)).Status);

        var added = await s.Support.AddNoteAsync(s.Customer.Id, "Called about the debit order date.", Reason, default);

        Assert.True(added.Ok, added.Error);
        var note = await s.H.Db.SupportNotes.SingleAsync();
        Assert.Equal("officer", note.Author);
        Assert.Equal(Reason, Assert.Single(Audits(s, "Support.NoteAdded")).Reason);
        note.Text = "Changed afterwards";
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.H.Db.SaveChangesAsync());
        s.H.Db.ChangeTracker.Clear();
        s.H.Db.SupportNotes.Remove(await s.H.Db.SupportNotes.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.H.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_credit_officer_can_confirm_identity_manually_and_it_is_recorded_under_their_name()
    {
        var s = await SupportHarness.CreateAsync();
        var before = s.H.Db.IdentityVerifications.Count();

        Assert.Equal(422, (await s.Support.ConfirmIdentityAsync(s.Customer.Id, "", Reason, default)).Status);
        Assert.Equal(422, (await s.Support.ConfirmIdentityAsync(s.Customer.Id, "Security questions", "short", default)).Status);
        var result = await s.Support.ConfirmIdentityAsync(s.Customer.Id, "Security questions", Reason, default);

        Assert.True(result.Ok, result.Error);
        var check = await s.H.Db.IdentityVerifications.OrderByDescending(v => v.Id).FirstAsync();
        Assert.Equal(before + 1, s.H.Db.IdentityVerifications.Count());
        Assert.Equal(VerificationResult.Passed, check.Result);
        Assert.Equal("officer", check.VerifiedBy);
        Assert.Contains("Security questions", check.Method);
        Assert.Equal(Reason, Assert.Single(Audits(s, "Support.IdentityConfirmed")).Reason);
    }

    [Fact]
    public async Task A_request_on_the_customers_behalf_needs_the_customers_confirmation_and_a_reason_and_uses_the_portal_service()
    {
        var s = await SupportHarness.CreateAsync();
        var loanId = s.H.Loan.Id;

        Assert.Equal(422, (await s.Support.CreateRequestAsync(s.Customer.Id, "balance", loanId, null, null, null, false, Reason, default)).Status);
        Assert.Equal(422, (await s.Support.CreateRequestAsync(s.Customer.Id, "balance", loanId, null, null, null, true, "", default)).Status);
        Assert.Equal(422, (await s.Support.CreateRequestAsync(s.Customer.Id, "rob-a-bank", loanId, null, null, null, true, Reason, default)).Status);
        Assert.Empty(s.H.Db.BalanceRequests);

        var result = await s.Support.CreateRequestAsync(s.Customer.Id, "balance", loanId, null, null, null, true, Reason, default);

        Assert.True(result.Ok, result.Error);
        Assert.Single(s.H.Db.BalanceRequests);
        Assert.True(result.Value!.ConfirmationSent);
        Assert.Contains(s.H.Sender.Sent, m => m.Subject.Contains(result.Value.Reference));
        var entry = Assert.Single(Audits(s, "Support.RequestCreated"));
        Assert.Equal(Reason, entry.Reason);
        Assert.Contains("customer confirmed", entry.Details);
    }

    [Fact]
    public async Task A_complaint_and_an_information_request_can_be_made_for_the_customer()
    {
        var s = await SupportHarness.CreateAsync();

        var complaint = await s.Support.CreateRequestAsync(s.Customer.Id, "complaint", null, null, "Service", "The customer says the call centre was rude.", true, Reason, default);
        var info = await s.Support.CreateRequestAsync(s.Customer.Id, "information", null, null, null, null, true, Reason, default);

        Assert.True(complaint.Ok, complaint.Error);
        Assert.True(info.Ok, info.Error);
        Assert.Single(s.H.Db.Complaints);
        Assert.Single(s.H.Db.AccessRequests);
    }

    [Fact]
    public async Task A_request_for_another_customers_loan_is_refused()
    {
        var s = await SupportHarness.CreateAsync();
        var other = await s.H.OtherAsync();

        var result = await s.Support.CreateRequestAsync(other.Id, "balance", s.H.Loan.Id, null, null, null, true, Reason, default);

        Assert.Equal(404, result.Status);
        Assert.Empty(s.H.Db.BalanceRequests);
        Assert.Empty(Audits(s, "Support.RequestCreated"));
    }

    [Fact]
    public async Task Every_action_on_an_unknown_customer_is_not_found_and_leaves_no_trace()
    {
        var s = await SupportHarness.CreateAsync();

        Assert.Equal(404, (await s.Support.UnlockAsync(99999, Reason, default)).Status);
        Assert.Equal(404, (await s.Support.ResendVerificationAsync(99999, true, Reason, default)).Status);
        Assert.Equal(404, (await s.Support.SendRecoveryAsync(99999, Reason, default)).Status);
        Assert.Equal(404, (await s.Support.AddNoteAsync(99999, "A note about nobody.", Reason, default)).Status);
        Assert.Equal(404, (await s.Support.ConfirmIdentityAsync(99999, "Questions", Reason, default)).Status);
        Assert.Equal(404, (await s.Support.CreateRequestAsync(99999, "information", null, null, null, null, true, Reason, default)).Status);
        Assert.DoesNotContain(s.H.Db.AuditLogs, a => a.Action.StartsWith("Support."));
    }

    // Impersonation would make the staff member's actions look like the customer's own and would let staff see the customer's codes.
    [Fact]
    public void There_is_no_way_to_view_or_sign_in_as_the_customer()
    {
        var routes = typeof(SupportController).GetMethods().SelectMany(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()).Select(a => a.Template);
        Assert.DoesNotContain(routes, r => r!.Contains("impersonat", StringComparison.OrdinalIgnoreCase) || r.Contains("view-as") || r.Contains("login") || r.Contains("token"));

        var ctor = typeof(SupportService).GetConstructors().Single().GetParameters().Select(p => p.ParameterType);
        Assert.DoesNotContain(typeof(TokenService), ctor);
    }
}

public class SupportQueueTests
{
    [Fact]
    public async Task People_who_have_not_verified_for_longer_than_the_limit_are_listed_and_newer_ones_are_not()
    {
        var s = await SupportHarness.CreateAsync();
        s.Account.EmailVerifiedAt = null;
        s.Account.CreatedAt = DateTime.UtcNow.AddDays(-5);
        await s.H.Db.SaveChangesAsync();

        var stuck = await s.Support.StuckAsync(3, 7, default);
        Assert.Contains(stuck, i => i.Kind == "Unverified" && i.CustomerId == s.Customer.Id && i.Detail.Contains("email"));

        Assert.DoesNotContain(await s.Support.StuckAsync(10, 7, default), i => i.Kind == "Unverified");
    }

    [Fact]
    public async Task A_draft_that_has_sat_idle_longer_than_the_limit_is_listed()
    {
        var s = await SupportHarness.CreateAsync();
        s.H.Db.LoanApplications.Add(new LoanApplication
        {
            ApplicationNumber = "APP-D2", CustomerId = s.Customer.Id, LoanProductId = s.H.S.H.Product.Id, RequestedAmount = 500m, TermMonths = 1,
            Status = ApplicationStatus.Draft, LastStep = 4, LastSavedAt = DateTime.UtcNow.AddDays(-9), Channel = ApplicationChannel.Website
        });
        await s.H.Db.SaveChangesAsync();

        var stuck = await s.Support.StuckAsync(3, 7, default);

        var item = Assert.Single(stuck, i => i.Kind == "DraftIdle");
        Assert.Equal("APP-D2", item.ApplicationNumber);
        Assert.Contains("step 4", item.Detail);
        Assert.DoesNotContain(await s.Support.StuckAsync(3, 30, default), i => i.Kind == "DraftIdle");
    }

    [Fact]
    public async Task A_referred_application_past_the_service_level_time_is_listed()
    {
        var s = await SupportHarness.CreateAsync();
        s.H.Db.LoanApplications.Add(new LoanApplication
        {
            ApplicationNumber = "APP-R1", CustomerId = s.Customer.Id, LoanProductId = s.H.S.H.Product.Id, RequestedAmount = 500m, TermMonths = 1,
            Status = ApplicationStatus.UnderReview, SubmittedAt = DateTime.UtcNow.AddDays(-14), Channel = ApplicationChannel.Website
        });
        s.H.Db.LoanApplications.Add(new LoanApplication
        {
            ApplicationNumber = "APP-R2", CustomerId = s.Customer.Id, LoanProductId = s.H.S.H.Product.Id, RequestedAmount = 500m, TermMonths = 1,
            Status = ApplicationStatus.UnderReview, SubmittedAt = DateTime.UtcNow, Channel = ApplicationChannel.Website
        });
        await s.H.Db.SaveChangesAsync();

        var late = (await s.Support.StuckAsync(3, 7, default)).Where(i => i.Kind == "ReferralLate").ToList();

        Assert.Equal("APP-R1", Assert.Single(late).ApplicationNumber);
    }

    [Fact]
    public async Task Viewing_the_queue_is_logged_and_the_defaults_come_from_parameters()
    {
        var s = await SupportHarness.CreateAsync();
        s.Account.CreatedAt = DateTime.UtcNow.AddDays(-2);
        s.Account.PhoneVerifiedAt = null;
        await s.H.Db.SaveChangesAsync();
        await s.H.SetParameterAsync(ParameterKeys.SupportUnverifiedDays, "1");

        var stuck = await s.Support.StuckAsync(null, null, default);

        Assert.Contains(stuck, i => i.Kind == "Unverified");
        Assert.Contains(s.H.Db.AuditLogs, a => a.Action == "Support.QueueViewed" && a.IsRead);
    }
}

public class DownloadMyInformationTests
{
    [Fact]
    public async Task A_consumer_can_ask_for_a_copy_of_their_information_once_and_it_shows_in_their_requests()
    {
        var h = await PortalHarness.CreateAsync();

        var first = await h.Requests.InformationAsync(h.Customer.Id, default);
        var second = await h.Requests.InformationAsync(h.Customer.Id, default);

        Assert.True(first.Ok, first.Error);
        Assert.Equal("InformationRequest", first.Value!.Kind);
        Assert.Equal(409, second.Status);
        var request = await h.Db.AccessRequests.SingleAsync();
        Assert.Equal(h.Customer.Id, request.CustomerId);
        Assert.Contains(await h.Requests.RequestsAsync(h.Customer.Id, default), r => r.Kind == "InformationRequest" && r.Reference == $"AR-{request.Id:D6}");
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Privacy.AccessRequested");
        Assert.Contains(h.Sender.Sent, m => m.Subject.Contains(first.Value.Reference));
    }

    [Fact]
    public async Task Answering_the_request_records_that_the_customers_file_was_read()
    {
        var h = await PortalHarness.CreateAsync();
        var request = (await h.Requests.InformationAsync(h.Customer.Id, default)).Value!;
        var records = new RecordsService(h.Db, h.S.Parameters, h.S.Days, h.S.User);

        var answered = await records.AnswerAccessRequestAsync(request.Id, default);

        Assert.True(answered.Ok, answered.Error);
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Customer.Viewed" && a.IsRead && a.EntityId == h.Customer.Id);
    }

    [Fact]
    public async Task An_information_request_through_the_portal_is_always_for_the_callers_own_record()
    {
        var h = await PortalHarness.CreateAsync();
        var other = await h.OtherAsync();

        var result = await h.ControllerFor(other.Id).Information(default);

        Assert.Equal(200, result.Status() ?? 200);
        Assert.Single(h.Db.AccessRequests);
        Assert.Equal(other.Id, h.Db.AccessRequests.Single().CustomerId);
    }

    [Fact]
    public async Task A_customer_file_is_audited_when_staff_download_a_document()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync();
        var document = await j.Db.CustomerDocuments.FirstAsync(d => d.HasContent);

        await j.Uploads.GetContentAsync(j.Customer.Id, document.Id, default);

        Assert.Contains(j.Db.AuditLogs, a => a.Action == "CustomerDocument.Viewed" && a.IsRead && a.EntityId == document.Id);
    }
}
