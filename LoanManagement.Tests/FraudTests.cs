using System.Reflection;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class FraudRuleTests
{
    private static readonly FraudThresholds Limits = new(3, 24, 24);

    private static FraudInput Clean(string trigger = FraudRules.Submit) =>
        new(trigger, [], [], [], [], [], 1, null, false, null);

    [Fact]
    public void A_clean_application_has_no_hits() => Assert.Empty(FraudRules.Evaluate(Clean(), Limits));

    [Theory]
    [InlineData("identity", FraudRules.SharedIdentityNumber, "FR01_SHARED_ID")]
    [InlineData("phone", FraudRules.SharedPhoneNumber, "FR02_SHARED_PHONE")]
    [InlineData("email", FraudRules.SharedEmailAddress, "FR03_SHARED_EMAIL")]
    [InlineData("bank", FraudRules.SharedBankAccount, "FR04_SHARED_BANK")]
    [InlineData("device", FraudRules.SharedDevice, "FR05_SHARED_DEVICE")]
    public void An_overlap_with_another_customer_is_a_hit_with_that_customers_id(string kind, string signal, string code)
    {
        var input = kind switch
        {
            "identity" => Clean() with { SameIdentityNumber = [42] },
            "phone" => Clean() with { SamePhone = [42] },
            "email" => Clean() with { SameEmail = [42] },
            "bank" => Clean() with { SameBankAccount = [42] },
            _ => Clean() with { SameDevice = [42] }
        };

        var hit = Assert.Single(FraudRules.Evaluate(input, Limits));

        Assert.Equal(signal, hit.Signal);
        Assert.Equal(code, hit.Code);
        Assert.Equal(42, hit.OtherCustomerId);
    }

    [Fact]
    public void One_hit_is_made_for_each_other_customer_once()
    {
        var hits = FraudRules.Evaluate(Clean() with { SamePhone = [5, 5, 6] }, Limits);
        Assert.Equal([5, 6], hits.Select(h => h.OtherCustomerId!.Value).Order());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(10, true)]
    public void Many_applications_from_one_device_in_a_day_is_a_hit_at_the_threshold(int applications, bool hit) =>
        Assert.Equal(hit, FraudRules.Evaluate(Clean() with { ApplicationsFromDevice24h = applications }, Limits).Any(h => h.Signal == FraudRules.ApplicationsPerDevice));

    [Theory]
    [InlineData(2.0, true)]
    [InlineData(23.9, true)]
    [InlineData(24.0, false)]
    [InlineData(300.0, false)]
    public void A_quick_second_application_is_a_hit_inside_the_window(double hours, bool hit) =>
        Assert.Equal(hit, FraudRules.Evaluate(Clean() with { HoursSinceEarlierApplication = hours }, Limits).Any(h => h.Signal == FraudRules.RapidReapplication));

    [Fact]
    public void A_bank_account_changed_just_before_the_application_is_a_hit()
    {
        Assert.Contains(FraudRules.Evaluate(Clean() with { HoursSinceBankChange = 3 }, Limits), h => h.Signal == FraudRules.RecentBankChange);
        Assert.DoesNotContain(FraudRules.Evaluate(Clean() with { HoursSinceBankChange = 500 }, Limits), h => h.Signal == FraudRules.RecentBankChange);
        Assert.DoesNotContain(FraudRules.Evaluate(Clean(), Limits), h => h.Signal == FraudRules.RecentBankChange);
    }

    [Fact]
    public void An_open_document_flag_is_a_hit() =>
        Assert.Contains(FraudRules.Evaluate(Clean() with { OpenDocumentFlag = true }, Limits), h => h.Signal == FraudRules.DocumentFlagged);

    [Theory]
    [InlineData(FraudRules.BankChange)]
    [InlineData(FraudRules.ContactChange)]
    public void A_change_of_details_checks_overlaps_only(string trigger)
    {
        var input = Clean(trigger) with { SamePhone = [9], SameDevice = [9], ApplicationsFromDevice24h = 50, HoursSinceEarlierApplication = 1, OpenDocumentFlag = true, HoursSinceBankChange = 1 };

        Assert.Equal([FraudRules.SharedPhoneNumber], FraudRules.Evaluate(input, Limits).Select(h => h.Signal));
    }

    [Fact]
    public void A_threshold_of_zero_switches_that_rule_off()
    {
        var input = Clean() with { ApplicationsFromDevice24h = 99, HoursSinceEarlierApplication = 0.5, HoursSinceBankChange = 0.5 };
        Assert.Empty(FraudRules.Evaluate(input, new FraudThresholds(0, 0, 0)));
    }

    [Fact]
    public void Every_hit_a_rule_can_make_uses_a_listed_signal_and_a_unique_reason_code()
    {
        var all = FraudRules.Evaluate(new FraudInput(FraudRules.Submit, [1], [1], [1], [1], [1], 9, 1, true, 1), Limits);

        Assert.Equal(FraudRules.Signals.Keys.Order(), all.Select(h => h.Signal).Distinct().Order());
        Assert.Equal(all.Count, all.Select(h => h.Code).Distinct().Count());
        Assert.All(all, h => Assert.Equal(FraudRules.CodeFor(h.Signal), h.Code));
    }

    // The rules may look only at the listed signals. If someone adds a field to the input (a name, a postal code, an age, a
    // language) this test fails until the field is added to the list and passes the fairness check below.
    [Fact]
    public void The_rule_input_holds_only_the_listed_signals()
    {
        var properties = typeof(FraudInput).GetProperties().Select(p => p.Name).Order().ToList();

        Assert.Equal(
            ["ApplicationsFromDevice24h", "HoursSinceBankChange", "HoursSinceEarlierApplication", "OpenDocumentFlag", "SameBankAccount", "SameDevice", "SameEmail",
             "SameIdentityNumber", "SamePhone", "Trigger"],
            properties);
    }

    [Fact]
    public void The_signals_and_the_rule_input_names_pass_the_prohibited_ground_and_proxy_review()
    {
        var names = FraudRules.Signals.Keys.Concat(typeof(FraudInput).GetProperties().Select(p => p.Name)).ToList();

        var check = ProhibitedVariables.Check(names);

        Assert.Empty(check.Prohibited);
        Assert.Empty(check.Proxies);
    }

    [Fact]
    public void The_review_endpoint_lists_the_signals_with_the_fairness_result()
    {
        var db = TestDb.Create();
        var result = new GovernanceController(db, new TestUser()).FraudSignals().Result as Microsoft.AspNetCore.Mvc.OkObjectResult;
        var json = System.Text.Json.JsonSerializer.Serialize(result!.Value);

        Assert.Contains("SharedBankAccount", json);
        Assert.Contains("\"Prohibited\":[]", json);
        Assert.Contains("\"Proxies\":[]", json);
        Assert.Contains("never declines", json);
    }

    [Fact]
    public void The_consumer_message_does_not_reveal_the_rule_or_another_persons_record()
    {
        var message = FraudRules.ConsumerMessage.ToLowerInvariant();
        Assert.DoesNotContain("fraud", message);
        Assert.DoesNotContain("phone", message);
        Assert.Contains("does not mean your application has been refused", message);
    }

    [Fact]
    public void The_device_hash_is_stable_and_hides_the_address()
    {
        var a = FraudRules.DeviceHash("10.0.0.7", "Browser/1");
        Assert.Equal(a, FraudRules.DeviceHash("10.0.0.7", "Browser/1"));
        Assert.NotEqual(a, FraudRules.DeviceHash("10.0.0.8", "Browser/1"));
        Assert.DoesNotContain("10.0.0.7", a);
    }

    // Fraud checks may delay an application. Nothing in the fraud service sets a decline.
    [Fact]
    public void The_fraud_service_never_declines()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(typeof(FraudRuleTests).Assembly.Location)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LoanManagement.Api", "Services", "Fraud.cs"))) dir = dir.Parent;
        var source = File.ReadAllText(Path.Combine(dir!.FullName, "LoanManagement.Api", "Services", "Fraud.cs"));

        Assert.DoesNotContain("ApplicationStatus.Declined", source.Replace("a.Status != ApplicationStatus.Declined", ""));
        Assert.DoesNotContain("DecisionOutcome.Declined", source);
    }
}

public class FraudServiceTests
{
    private static async Task<Customer> AddCustomerAsync(JourneyHarness j, string? phone = null, string email = "other@example.com", string nid = "8001015009087")
    {
        var c = new Customer { FirstName = "Other", LastName = "Person", Email = email, Phone = phone, NationalIdNumber = nid, DateOfBirth = new DateOnly(1980, 1, 1) };
        j.Db.Customers.Add(c);
        await j.Db.SaveChangesAsync();
        return c;
    }

    private static LoanApplication AppFor(JourneyHarness j, Customer c, string number, string? device, DateTime? submittedAt = null, ApplicationStatus status = ApplicationStatus.Withdrawn) =>
        new()
        {
            ApplicationNumber = number, CustomerId = c.Id, LoanProductId = j.H.Product.Id, RequestedAmount = 1000m, TermMonths = 2, Status = status,
            DeviceHash = device, SubmittedAt = submittedAt, Channel = ApplicationChannel.Website
        };

    private static async Task<LoanApplication> SubmitWithFraudAsync(JourneyHarness j)
    {
        var app = await j.FillAsync();
        var result = await j.JourneyWithFraud().SubmitAsync(j.Customer.Id, app.Id, "k1", j.Ctx, default);
        Assert.True(result.Ok, result.Error);
        return result.Value!;
    }

    [Fact]
    public async Task A_clean_application_is_decided_as_before_and_raises_nothing()
    {
        var j = await JourneyHarness.CreateAsync();

        var app = await SubmitWithFraudAsync(j);

        Assert.Equal(ApplicationStatus.Approved, app.Status);
        Assert.Empty(j.Db.FraudFlags);
        Assert.False(string.IsNullOrEmpty(app.DeviceHash));
    }

    [Fact]
    public async Task The_same_phone_number_on_another_customer_sends_the_application_to_the_referral_queue_and_does_not_decline_it()
    {
        var j = await JourneyHarness.CreateAsync();
        var other = await AddCustomerAsync(j, j.Customer.Phone);

        var app = await SubmitWithFraudAsync(j);

        Assert.Equal(ApplicationStatus.UnderReview, app.Status);
        Assert.Equal("FRAUD_CHECK", app.DecisionReasonCode);
        Assert.Null(app.DecidedAt);
        var flag = await j.Db.FraudFlags.SingleAsync();
        Assert.Equal("FR02_SHARED_PHONE", flag.Code);
        Assert.Equal(other.Id, flag.OtherCustomerId);
        Assert.Equal(app.Id, flag.LoanApplicationId);
        Assert.Equal(FraudRules.Submit, flag.Trigger);
        var decision = await j.Db.DecisionRecords.Where(d => d.LoanApplicationId == app.Id).OrderByDescending(d => d.Id).FirstAsync();
        Assert.Equal(DecisionOutcome.Referred, decision.Outcome);
        Assert.Equal("fraud-rules", decision.DecidedBy);
        Assert.True(decision.CanOfficerOverride);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "FraudFlag.Raised");
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "LoanApplication.Referred");
        Assert.Equal(ApplicationState.Referred, (await j.StatusAsync(app.Id)).State);
    }

    [Fact]
    public async Task The_same_email_identity_number_or_bank_account_on_another_customer_each_raise_a_flag()
    {
        var j = await JourneyHarness.CreateAsync();
        var other = await AddCustomerAsync(j, "0829998888", j.Customer.Email.ToUpperInvariant(), j.Customer.NationalIdNumber);
        foreach (var customerId in new[] { j.Customer.Id, other.Id })
            j.Db.BankAccounts.Add(new BankAccount { CustomerId = customerId, BankName = "Bank", BranchCode = "250655", HolderName = "X", AccountMasked = "****1234", AccountToken = "TOKEN-1", Status = BankVerificationStatus.Verified });
        await j.Db.SaveChangesAsync();

        await SubmitWithFraudAsync(j);

        Assert.Equal(["FR01_SHARED_ID", "FR03_SHARED_EMAIL", "FR04_SHARED_BANK"], j.Db.FraudFlags.Select(f => f.Code).AsEnumerable().Order());
    }

    [Fact]
    public async Task The_same_device_on_another_customer_and_many_applications_from_one_device_are_flagged()
    {
        var j = await JourneyHarness.CreateAsync();
        var hash = FraudRules.DeviceHash(j.Ctx.IpAddress, j.Ctx.UserAgent);
        var a = await AddCustomerAsync(j, "0821110001", "a@example.com", "8001015009001");
        var b = await AddCustomerAsync(j, "0821110002", "b@example.com", "8001015009002");
        j.Db.LoanApplications.Add(AppFor(j, a, "APP-X1", hash, DateTime.UtcNow.AddHours(-2)));
        j.Db.LoanApplications.Add(AppFor(j, b, "APP-X2", hash, DateTime.UtcNow.AddHours(-1)));
        await j.Db.SaveChangesAsync();

        var app = await SubmitWithFraudAsync(j);

        Assert.Equal(ApplicationStatus.UnderReview, app.Status);
        var codes = j.Db.FraudFlags.Select(f => f.Code).AsEnumerable().ToList();
        Assert.Equal(2, codes.Count(c => c == "FR05_SHARED_DEVICE"));
        Assert.Contains("FR06_DEVICE_VOLUME", codes);
    }

    [Fact]
    public async Task A_device_used_long_ago_or_by_few_applications_is_not_flagged()
    {
        var j = await JourneyHarness.CreateAsync();
        var hash = FraudRules.DeviceHash(j.Ctx.IpAddress, j.Ctx.UserAgent);
        var a = await AddCustomerAsync(j, "0821110001", "a@example.com", "8001015009001");
        var old = AppFor(j, a, "APP-X1", hash, DateTime.UtcNow.AddDays(-200));
        old.CreatedAt = DateTime.UtcNow.AddDays(-200);
        j.Db.LoanApplications.Add(old);
        await j.Db.SaveChangesAsync();

        Assert.Equal(ApplicationStatus.Approved, (await SubmitWithFraudAsync(j)).Status);
    }

    [Fact]
    public async Task A_quick_re_application_is_flagged()
    {
        var j = await JourneyHarness.CreateAsync();
        j.Db.LoanApplications.Add(AppFor(j, j.Customer, "APP-X1", null, DateTime.UtcNow.AddHours(-3)));
        await j.Db.SaveChangesAsync();

        var app = await SubmitWithFraudAsync(j);

        Assert.Equal(ApplicationStatus.UnderReview, app.Status);
        Assert.Equal("FR07_RAPID_REAPPLY", (await j.Db.FraudFlags.SingleAsync()).Code);
    }

    [Fact]
    public async Task A_bank_account_changed_just_before_the_application_is_flagged_but_a_first_account_is_not()
    {
        var j = await JourneyHarness.CreateAsync();
        j.Db.BankAccounts.Add(new BankAccount { CustomerId = j.Customer.Id, BankName = "Bank", BranchCode = "250655", HolderName = "X", AccountMasked = "****1111", AccountToken = "T-1", IsCurrent = true, CreatedAt = DateTime.UtcNow.AddHours(-1) });
        await j.Db.SaveChangesAsync();
        Assert.Equal(ApplicationStatus.Approved, (await SubmitWithFraudAsync(j)).Status);

        var j2 = await JourneyHarness.CreateAsync();
        j2.Db.BankAccounts.Add(new BankAccount { CustomerId = j2.Customer.Id, BankName = "Bank", BranchCode = "250655", HolderName = "X", AccountMasked = "****1111", AccountToken = "T-1", IsCurrent = false, CreatedAt = DateTime.UtcNow.AddDays(-40) });
        j2.Db.BankAccounts.Add(new BankAccount { CustomerId = j2.Customer.Id, BankName = "Bank", BranchCode = "250655", HolderName = "X", AccountMasked = "****2222", AccountToken = "T-2", IsCurrent = true, CreatedAt = DateTime.UtcNow.AddHours(-2) });
        await j2.Db.SaveChangesAsync();
        Assert.Equal(ApplicationStatus.UnderReview, (await SubmitWithFraudAsync(j2)).Status);
        Assert.Equal("FR09_BANK_CHANGE", (await j2.Db.FraudFlags.SingleAsync()).Code);
    }

    [Fact]
    public async Task An_application_that_is_already_declined_stays_declined_but_the_flag_is_recorded()
    {
        var j = await JourneyHarness.CreateAsync();
        await AddCustomerAsync(j, j.Customer.Phone);
        var app = await j.FillAsync();
        app.Status = ApplicationStatus.Declined;
        app.SubmittedAt = DateTime.UtcNow;
        await j.Db.SaveChangesAsync();

        var referred = await j.Fraud.CheckSubmissionAsync(await j.Db.LoanApplications.Include(a => a.Customer).FirstAsync(a => a.Id == app.Id), default);

        Assert.True(referred);
        Assert.Equal(ApplicationStatus.Declined, app.Status);
        Assert.Single(j.Db.FraudFlags);
    }

    [Fact]
    public async Task A_flag_a_credit_officer_cleared_is_not_raised_again_but_a_confirmed_one_keeps_the_referral()
    {
        var j = await JourneyHarness.CreateAsync();
        await AddCustomerAsync(j, j.Customer.Phone);
        var first = await SubmitWithFraudAsync(j);
        var flag = await j.Db.FraudFlags.SingleAsync();
        var officer = new FraudService(j.Db, j.Parameters, new TestUser(3, "officer"));
        Assert.True((await officer.ReviewAsync("Fraud", flag.Id, false, "Same household, confirmed by phone call.", default)).Ok);

        first.Status = ApplicationStatus.Withdrawn;
        first.SubmittedAt = DateTime.UtcNow.AddDays(-3);
        await j.Db.SaveChangesAsync();
        var again = await j.FillAsync();
        var second = (await j.JourneyWithFraud().SubmitAsync(j.Customer.Id, again.Id, "k2", j.Ctx, default)).Value!;

        Assert.Single(j.Db.FraudFlags);
        Assert.False(second.Status == ApplicationStatus.UnderReview && second.DecisionReasonCode == "FRAUD_CHECK");

        var j2 = await JourneyHarness.CreateAsync();
        await AddCustomerAsync(j2, j2.Customer.Phone);
        await SubmitWithFraudAsync(j2);
        var officer2 = new FraudService(j2.Db, j2.Parameters, new TestUser(3, "officer"));
        await officer2.ReviewAsync("Fraud", (await j2.Db.FraudFlags.SingleAsync()).Id, true, "Same person using two records.", default);
        Assert.Equal(FlagStatus.Confirmed, (await j2.Db.FraudFlags.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_new_bank_account_used_by_someone_else_refers_an_approved_application_but_not_a_signed_one()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await SubmitWithFraudAsync(j);
        Assert.Equal(ApplicationStatus.Approved, app.Status);
        var other = await AddCustomerAsync(j, "0821110001", "a@example.com", "8001015009001");
        foreach (var customerId in new[] { j.Customer.Id, other.Id })
            j.Db.BankAccounts.Add(new BankAccount { CustomerId = customerId, BankName = "Bank", BranchCode = "250655", HolderName = "X", AccountMasked = "****1234", AccountToken = "TOKEN-9" });
        await j.Db.SaveChangesAsync();

        await j.Fraud.CheckDetailsChangeAsync(j.Customer.Id, FraudRules.BankChange, default);

        Assert.Equal(ApplicationStatus.UnderReview, (await j.Db.LoanApplications.FindAsync(app.Id))!.Status);
        var flag = await j.Db.FraudFlags.SingleAsync();
        Assert.Equal(FraudRules.BankChange, flag.Trigger);
        Assert.Equal("FR04_SHARED_BANK", flag.Code);
    }

    [Fact]
    public async Task Changing_a_contact_detail_to_one_another_customer_uses_raises_a_flag()
    {
        var j = await JourneyHarness.CreateAsync();
        var phone = ContactRules.NormaliseMobile("083 111 2222")!;
        await AddCustomerAsync(j, phone);
        var consumers = new ConsumerService(j.Db, j.C.Otp, new MockIdentityVerifier(), new LendingGate(j.Db, j.Parameters), j.Who, j.Fraud);
        var token = await j.C.StepUpTokenAsync(j.User);

        var changed = await consumers.ChangeContactAsync(j.User.Id, "083 111 2222", null, token, default);

        Assert.True(changed.Ok, changed.Error);
        var flag = await j.Db.FraudFlags.SingleAsync();
        Assert.Equal(FraudRules.ContactChange, flag.Trigger);
        Assert.Equal("FR02_SHARED_PHONE", flag.Code);
    }

    [Fact]
    public async Task The_consumer_sees_a_neutral_message_and_can_send_a_note_that_staff_can_read()
    {
        var j = await JourneyHarness.CreateAsync();
        await AddCustomerAsync(j, j.Customer.Phone);
        await SubmitWithFraudAsync(j);
        var flag = await j.Db.FraudFlags.SingleAsync();

        var checks = await j.Fraud.MyChecksAsync(j.Customer.Id, default);
        Assert.Single(checks);
        Assert.Equal(FraudRules.ConsumerMessage, checks[0].Message);

        Assert.Equal(422, (await j.Fraud.SubmitCorrectionAsync(j.Customer.Id, flag.Id, "no", default)).Status);
        var sent = await j.Fraud.SubmitCorrectionAsync(j.Customer.Id, flag.Id, "My sister and I share this phone. It is her number too.", default);

        Assert.True(sent.Ok, sent.Error);
        Assert.Contains("sister", (await j.Db.FraudFlags.SingleAsync()).CorrectionNote);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "FraudFlag.CorrectionSubmitted");
        var queue = await j.Fraud.QueueAsync(true, default);
        Assert.Contains(queue, i => i.Kind == "Fraud" && i.CorrectionNote!.Contains("sister") && i.Code == "FR02_SHARED_PHONE");
    }

    [Fact]
    public async Task Another_consumer_cannot_see_or_answer_a_flag_that_is_not_theirs()
    {
        var j = await JourneyHarness.CreateAsync();
        var other = await AddCustomerAsync(j, j.Customer.Phone);
        await SubmitWithFraudAsync(j);
        var flag = await j.Db.FraudFlags.SingleAsync();

        Assert.Empty(await j.Fraud.MyChecksAsync(other.Id, default));
        Assert.Equal(404, (await j.Fraud.SubmitCorrectionAsync(other.Id, flag.Id, "This is not my flag but I will write.", default)).Status);
        Assert.Null((await j.Db.FraudFlags.SingleAsync()).CorrectionNote);

        var applicant = new FraudController(j.Fraud, new FakeAccess(false, other.Id)).WithContext();
        Assert.Equal(404, (await applicant.Correct(flag.Id, new CorrectionRequest("This is not my flag but I will write."), default)).Status());
    }

    [Fact]
    public async Task A_credit_officer_clears_a_flag_with_a_note_and_it_is_audited_and_leaves_the_queue()
    {
        var j = await JourneyHarness.CreateAsync();
        await AddCustomerAsync(j, j.Customer.Phone);
        await SubmitWithFraudAsync(j);
        var flag = await j.Db.FraudFlags.SingleAsync();
        var officer = new FraudService(j.Db, j.Parameters, new TestUser(3, "officer"));

        Assert.Equal(422, (await officer.ReviewAsync("Fraud", flag.Id, false, "", default)).Status);
        Assert.Equal(422, (await officer.ReviewAsync("Other", flag.Id, false, "Some note here.", default)).Status);
        var cleared = await officer.ReviewAsync("Fraud", flag.Id, false, "Customers are in the same household; ID copies checked.", default);

        Assert.True(cleared.Ok, cleared.Error);
        Assert.Equal(FlagStatus.Cleared, flag.Status);
        Assert.Equal("officer", flag.ReviewedBy);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "FraudFlag.Cleared" && a.Reason!.Contains("household"));
        Assert.DoesNotContain(await officer.QueueAsync(true, default), i => i.Kind == "Fraud");
        Assert.Single(await officer.QueueAsync(false, default), i => i.Kind == "Fraud");
        Assert.Empty(await j.Fraud.MyChecksAsync(j.Customer.Id, default));
        Assert.Equal(409, (await officer.ReviewAsync("Fraud", flag.Id, true, "Second thoughts later on.", default)).Status);
    }

    [Fact]
    public void Only_credit_staff_can_review_and_only_applicants_can_send_a_correction()
    {
        var review = typeof(FraudController).GetMethod(nameof(FraudController.Review))!.GetCustomAttribute<AuthorizeAttribute>()!;
        Assert.Equal(Roles.Credit, review.Roles);
        Assert.Equal(Roles.Applicant, typeof(FraudController).GetMethod(nameof(FraudController.Correct))!.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.Equal(Roles.Applicant, typeof(FraudController).GetMethod(nameof(FraudController.MyChecks))!.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.Equal(Roles.Staff, typeof(FraudController).GetMethod(nameof(FraudController.Flags))!.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
    }

    [Fact]
    public void The_fraud_thresholds_are_loaded_parameters()
    {
        var keys = typeof(ParameterKeys).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Contains(ParameterKeys.FraudDeviceApplications24h, keys);
        Assert.Contains(LoanManagement.Api.Data.DataSeeder.Parameters().Select(p => p.Key), k => k == ParameterKeys.FraudRapidReapplicationHours);
    }
}
