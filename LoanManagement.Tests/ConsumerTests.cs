using System.Text.RegularExpressions;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class RecordingSender : IMessageSender
{
    public bool IsMock => true;
    public List<(DeliveryChannel Channel, string Subject, string Body)> Sent { get; } = [];

    public Task<string> SendAsync(DeliveryChannel channel, Customer customer, string subject, string body, CancellationToken ct)
    {
        Sent.Add((channel, subject, body));
        return Task.FromResult("recorded");
    }

    public string LastCode() => Regex.Match(Sent.Last().Body, @"Your code is (\d{6})").Groups[1].Value;
}

public class ConsumerHarness
{
    public const string StrongPassword = "Sunny-Day-4711";

    public OriginationHarness H { get; }
    public AppDbContext Db => H.Db;
    public RecordingSender Sender { get; } = new();
    public ConsumerService Consumers { get; }
    public OtpService Otp { get; }

    public ConsumerHarness(bool sandbox = true)
    {
        H = new OriginationHarness(sandbox: sandbox);
        var gate = new LendingGate(Db, new RegulatoryParameters(Db));
        Otp = new OtpService(Db, Sender, gate);
        Consumers = new ConsumerService(Db, Otp, new MockIdentityVerifier(), gate, new TestUser(7, "officer"));
    }

    // A valid South African identity number: YYMMDD, four digits, citizen, A = 8, and the Luhn check digit.
    public static string MakeId(string yymmdd, int sequence)
    {
        var prefix = yymmdd + sequence.ToString("D4") + "08";
        var sum = 0;
        var doubled = true;
        for (var i = prefix.Length - 1; i >= 0; i--)
        {
            var n = prefix[i] - '0';
            if (doubled) { n *= 2; if (n > 9) n -= 9; }
            sum += n;
            doubled = !doubled;
        }
        return prefix + ((10 - sum % 10) % 10);
    }

    public static ConsumerRegistration Registration(string email = "sipho@example.com", string mobile = "082 123 4567", string? id = null, string password = StrongPassword) =>
        new("Sipho", "Dlamini", id ?? MakeId("900101", 1234), mobile, email, password, "en", true);

    public async Task<AppUser> RegisterAsync(string email = "sipho@example.com", string mobile = "082 123 4567", string? id = null)
    {
        var result = await Consumers.RegisterAsync(Registration(email, mobile, id), default);
        Assert.True(result.Ok, result.Error);
        return result.Value!.User;
    }

    // Verifies both contact details using the codes that were sent.
    public async Task VerifyBothAsync(AppUser user, RegisterOutcome? outcome = null)
    {
        var mobile = outcome?.MobileTestCode ?? Sender.Sent.Last(s => s.Channel == DeliveryChannel.Sms).Body;
        var code = Regex.Match(mobile, @"(\d{6})").Value;
        Assert.True((await Consumers.VerifyContactAsync(user.Id, true, code, default)).Ok);
        var email = Regex.Match(Sender.Sent.Last(s => s.Channel == DeliveryChannel.Email).Body, @"Your code is (\d{6})").Groups[1].Value;
        Assert.True((await Consumers.VerifyContactAsync(user.Id, false, email, default)).Ok);
    }

    public async Task<string> StepUpTokenAsync(AppUser user)
    {
        // The resend wait does not apply to a first request; for later ones the previous code is moved back in time.
        foreach (var pin in await Db.OneTimePins.Where(o => o.UserId == user.Id).ToListAsync()) pin.CreatedAt = pin.CreatedAt.AddMinutes(-2);
        await Db.SaveChangesAsync();
        var started = await Consumers.StartStepUpAsync(user.Id, default);
        Assert.True(started.Ok, started.Error);
        var verified = await Consumers.VerifyStepUpAsync(user.Id, Sender.LastCode(), default);
        Assert.True(verified.Ok, verified.Error);
        return verified.Value.Token;
    }
}

public class PasswordPolicyTests
{
    [Fact]
    public void A_strong_password_is_accepted()
    {
        Assert.Empty(PasswordPolicy.Check("Sunny-Day-4711", "Sipho", "Dlamini", "sipho@example.com"));
    }

    [Theory]
    [InlineData("Short1a")]
    [InlineData("alllowercase123")]
    [InlineData("ALLUPPERCASE123")]
    [InlineData("NoDigitsHereAtAll")]
    [InlineData("Password12345")]
    [InlineData("aaaaaaaaaaAA1")]
    public void A_weak_password_is_refused(string password)
    {
        Assert.NotEmpty(PasswordPolicy.Check(password));
    }

    [Fact]
    public void A_password_that_contains_the_persons_own_details_is_refused()
    {
        Assert.NotEmpty(PasswordPolicy.Check("Sipho-Rocks-2024", "Sipho", "Dlamini", "sipho@example.com"));
        Assert.NotEmpty(PasswordPolicy.Check("Xx-dlamini-77AB", "Sipho", "Dlamini"));
    }
}

public class SignInLockoutTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_fifth_wrong_password_locks_the_account_for_a_while()
    {
        var failures = 0;
        DateTime? locked = null;
        for (var i = 0; i < SignInLockout.MaxFailures - 1; i++) (failures, locked) = SignInLockout.OnFailure(failures, Now);
        Assert.Null(locked);
        Assert.Equal(4, failures);

        (failures, locked) = SignInLockout.OnFailure(failures, Now);

        Assert.Equal(Now.AddMinutes(SignInLockout.LockMinutes), locked);
        Assert.Equal(0, failures);
        Assert.True(SignInLockout.IsLocked(locked, Now.AddMinutes(1)));
        Assert.False(SignInLockout.IsLocked(locked, Now.AddMinutes(SignInLockout.LockMinutes)));
        Assert.Equal(15, SignInLockout.MinutesLeft(locked, Now));
    }
}

public class ContactRulesTests
{
    [Theory]
    [InlineData("082 123 4567", "+27821234567")]
    [InlineData("0821234567", "+27821234567")]
    [InlineData("+27 82 123 4567", "+27821234567")]
    [InlineData("27821234567", "+27821234567")]
    [InlineData("0027821234567", "+27821234567")]
    public void Mobile_numbers_are_put_in_one_form(string input, string expected)
    {
        Assert.Equal(expected, ContactRules.NormaliseMobile(input));
    }

    [Theory]
    [InlineData("0111234567")]
    [InlineData("12345")]
    [InlineData("")]
    [InlineData("082 123 45")]
    public void Anything_that_is_not_a_mobile_number_is_refused(string input)
    {
        Assert.Null(ContactRules.NormaliseMobile(input));
    }

    [Fact]
    public void Email_addresses_are_checked_and_lower_cased()
    {
        Assert.Equal("a@b.co.za", ContactRules.NormaliseEmail("  A@B.co.za "));
        Assert.Null(ContactRules.NormaliseEmail("not-an-email"));
        Assert.Null(ContactRules.NormaliseEmail("a@b"));
    }

    [Fact]
    public void Contact_details_are_masked()
    {
        Assert.Equal("********4567", ContactRules.MaskMobile("+27821234567"));
        Assert.Equal("s****@example.com", ContactRules.MaskEmail("sipho@example.com"));
    }

    [Fact]
    public void A_code_is_six_digits_and_only_matches_its_own_hash()
    {
        var code = OtpRules.NewCode();
        var salt = OtpRules.NewSalt();
        var hash = OtpRules.Hash(code, salt);

        Assert.Matches(@"^\d{6}$", code);
        Assert.True(OtpRules.Matches(code, salt, hash));
        Assert.False(OtpRules.Matches(code == "000000" ? "000001" : "000000", salt, hash));
        Assert.DoesNotContain(code, hash);
    }
}

public class ConsumerRegistrationTests
{
    [Fact]
    public async Task A_valid_sign_up_creates_a_linked_account_customer_consent_and_identity_record()
    {
        var h = new ConsumerHarness();

        var result = await h.Consumers.RegisterAsync(ConsumerHarness.Registration(), default);

        Assert.True(result.Ok, result.Error);
        var user = await h.Db.Users.Include(u => u.Customer).SingleAsync(u => u.Username == "sipho@example.com");
        Assert.Equal(UserRole.Applicant, user.Role);
        Assert.Equal("+27821234567", user.Phone);
        Assert.Null(user.PhoneVerifiedAt);
        Assert.Equal(new DateOnly(1990, 1, 1), user.Customer!.DateOfBirth);
        Assert.NotEqual(StrongPasswordText, user.PasswordHash);
        Assert.Contains(h.Db.ConsentRecords, c => c.CustomerId == user.CustomerId && c.Purpose == "Privacy notice");
        Assert.Contains(h.Db.IdentityVerifications, v => v.CustomerId == user.CustomerId && v.Result == VerificationResult.Passed);
        Assert.Equal(2, h.Sender.Sent.Count);
        Assert.NotNull(result.Value!.MobileTestCode);
        Assert.NotNull(result.Value.EmailTestCode);
    }

    private const string StrongPasswordText = ConsumerHarness.StrongPassword;

    [Fact]
    public async Task Outside_test_mode_no_code_is_returned_and_a_mock_identity_check_is_not_recorded()
    {
        var h = new ConsumerHarness(sandbox: false);

        var result = await h.Consumers.RegisterAsync(ConsumerHarness.Registration(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Null(result.Value!.MobileTestCode);
        Assert.Empty(h.Db.IdentityVerifications.Where(v => v.VerifiedBy == "website"));
    }

    [Theory]
    [InlineData("1234567890123")]
    [InlineData("not an id")]
    [InlineData("")]
    public async Task An_invalid_identity_number_is_refused(string id)
    {
        var h = new ConsumerHarness();

        var result = await h.Consumers.RegisterAsync(ConsumerHarness.Registration(id: id), default);

        Assert.Equal(422, result.Status);
    }

    [Fact]
    public async Task Someone_under_eighteen_is_refused()
    {
        var h = new ConsumerHarness();
        var young = ConsumerHarness.MakeId(DateTime.UtcNow.AddYears(-16).ToString("yyMMdd"), 4321);

        Assert.Equal(422, (await h.Consumers.RegisterAsync(ConsumerHarness.Registration(id: young), default)).Status);
    }

    [Fact]
    public async Task A_weak_password_a_bad_mobile_a_bad_email_and_no_privacy_confirmation_are_refused()
    {
        var h = new ConsumerHarness();

        Assert.Equal(422, (await h.Consumers.RegisterAsync(ConsumerHarness.Registration(password: "weak"), default)).Status);
        Assert.Equal(422, (await h.Consumers.RegisterAsync(ConsumerHarness.Registration(mobile: "0111234567"), default)).Status);
        Assert.Equal(422, (await h.Consumers.RegisterAsync(ConsumerHarness.Registration(email: "nope"), default)).Status);
        Assert.Equal(422, (await h.Consumers.RegisterAsync(ConsumerHarness.Registration() with { PrivacyAccepted = false }, default)).Status);
        Assert.Equal(422, (await h.Consumers.RegisterAsync(ConsumerHarness.Registration() with { Language = "xx" }, default)).Status);
        Assert.Empty(h.Db.Users);
    }

    [Fact]
    public async Task A_second_account_for_the_same_identity_number_or_email_gets_the_same_vague_answer()
    {
        var h = new ConsumerHarness();
        await h.RegisterAsync();

        var sameId = await h.Consumers.RegisterAsync(ConsumerHarness.Registration(email: "other@example.com", mobile: "083 555 1234"), default);
        var sameEmail = await h.Consumers.RegisterAsync(ConsumerHarness.Registration(id: ConsumerHarness.MakeId("850505", 2222), mobile: "083 555 1234"), default);

        Assert.Equal(409, sameId.Status);
        Assert.Equal(sameId.Error, sameEmail.Error);
        Assert.Equal(1, await h.Db.Users.CountAsync(u => u.Role == UserRole.Applicant));
    }

    [Fact]
    public async Task The_same_mobile_number_on_another_customer_is_flagged_for_review_not_blocked()
    {
        var h = new ConsumerHarness();
        h.Db.Customers.Add(new Customer { FirstName = "Old", LastName = "Record", Email = "old@example.com", Phone = "+27821234567", NationalIdNumber = ConsumerHarness.MakeId("700101", 1111), DateOfBirth = new DateOnly(1970, 1, 1) });
        await h.Db.SaveChangesAsync();

        await h.RegisterAsync();

        var flag = await h.Db.DuplicateCandidates.SingleAsync();
        Assert.Equal(DuplicateReason.Phone, flag.Reason);
        Assert.Equal(DuplicateStatus.Open, flag.Status);
        Assert.DoesNotContain("+27821234567", flag.Detail);

        Assert.Equal(422, (await h.Consumers.ReviewDuplicateAsync(flag.Id, false, "", default)).Status);
        Assert.Equal(DuplicateStatus.Dismissed, (await h.Consumers.ReviewDuplicateAsync(flag.Id, false, "Different people, family phone", default)).Value!.Status);
        Assert.Equal(1, await h.Db.DuplicateCandidates.CountAsync());
    }
}

public class OtpFlowTests
{
    [Fact]
    public async Task The_right_codes_verify_the_mobile_number_and_the_email_address()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();

        await h.VerifyBothAsync(user);

        var saved = await h.Db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.NotNull(saved.PhoneVerifiedAt);
        Assert.NotNull(saved.EmailVerifiedAt);
    }

    [Fact]
    public async Task The_code_is_not_stored_and_a_wrong_code_counts_a_try()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        var code = Regex.Match(h.Sender.Sent.First(s => s.Channel == DeliveryChannel.Sms).Body, @"(\d{6})").Value;
        var wrong = code == "000000" ? "000001" : "000000";

        var result = await h.Consumers.VerifyContactAsync(user.Id, true, wrong, default);

        Assert.Equal(422, result.Status);
        Assert.Contains("4 tries", result.Error);
        var pin = await h.Db.OneTimePins.AsNoTracking().FirstAsync(o => o.Purpose == OtpPurpose.VerifyMobile);
        Assert.DoesNotContain(code, pin.CodeHash);
        Assert.NotEqual(code, pin.Salt);
        Assert.Equal(1, pin.Attempts);
    }

    [Fact]
    public async Task Five_wrong_codes_cancel_the_code_even_if_the_next_one_is_right()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        var code = Regex.Match(h.Sender.Sent.First(s => s.Channel == DeliveryChannel.Sms).Body, @"(\d{6})").Value;
        var wrong = code == "000000" ? "000001" : "000000";

        for (var i = 0; i < OtpRules.MaxAttempts; i++) await h.Consumers.VerifyContactAsync(user.Id, true, wrong, default);
        var late = await h.Consumers.VerifyContactAsync(user.Id, true, code, default);

        Assert.False(late.Ok);
        Assert.Null((await h.Db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).PhoneVerifiedAt);
    }

    [Fact]
    public async Task An_expired_code_is_refused()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        var code = Regex.Match(h.Sender.Sent.First(s => s.Channel == DeliveryChannel.Sms).Body, @"(\d{6})").Value;
        foreach (var pin in h.Db.OneTimePins) pin.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await h.Db.SaveChangesAsync();

        var result = await h.Consumers.VerifyContactAsync(user.Id, true, code, default);

        Assert.Contains("expired", result.Error);
    }

    [Fact]
    public async Task A_new_code_cannot_be_asked_for_straight_away_and_the_old_code_stops_working()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        var first = Regex.Match(h.Sender.Sent.First(s => s.Channel == DeliveryChannel.Sms).Body, @"(\d{6})").Value;

        Assert.Equal(429, (await h.Consumers.SendVerificationAsync(user.Id, true, default)).Status);

        foreach (var pin in h.Db.OneTimePins) pin.CreatedAt = pin.CreatedAt.AddMinutes(-2);
        await h.Db.SaveChangesAsync();
        Assert.True((await h.Consumers.SendVerificationAsync(user.Id, true, default)).Ok);

        var second = h.Sender.LastCode();
        if (second != first) Assert.False((await h.Consumers.VerifyContactAsync(user.Id, true, first, default)).Ok);
        Assert.True((await h.Consumers.VerifyContactAsync(user.Id, true, second, default)).Ok);
    }

    [Fact]
    public async Task A_code_sent_to_an_old_number_cannot_verify_a_new_one()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        await h.VerifyBothAsync(user);
        foreach (var pin in h.Db.OneTimePins) pin.CreatedAt = pin.CreatedAt.AddMinutes(-5);
        await h.Db.SaveChangesAsync();

        var token = await h.StepUpTokenAsync(user);
        var change = await h.Consumers.ChangeContactAsync(user.Id, "083 999 8888", null, token, default);

        Assert.True(change.Ok, change.Error);
        var saved = await h.Db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.Equal("+27839998888", saved.Phone);
        Assert.Null(saved.PhoneVerifiedAt);
        Assert.NotNull(saved.EmailVerifiedAt);
        Assert.True((await h.Consumers.VerifyContactAsync(user.Id, true, change.Value!.MobileTestCode, default)).Ok);
    }
}

public class StepUpAndPreferenceTests
{
    private static async Task<(ConsumerHarness H, AppUser User)> VerifiedUserAsync()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        await h.VerifyBothAsync(user);
        return (h, user);
    }

    [Fact]
    public async Task A_step_up_needs_a_verified_contact_and_the_token_works_once()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        Assert.Equal(422, (await h.Consumers.StartStepUpAsync(user.Id, default)).Status);

        await h.VerifyBothAsync(user);
        var token = await h.StepUpTokenAsync(user);

        Assert.True(await h.Otp.ConsumeStepUpAsync(user.Id, token, default));
        Assert.False(await h.Otp.ConsumeStepUpAsync(user.Id, token, default));
        Assert.False(await h.Otp.ConsumeStepUpAsync(user.Id, "made-up", default));
    }

    [Fact]
    public async Task A_step_up_token_belongs_to_one_person_and_expires()
    {
        var (h, user) = await VerifiedUserAsync();
        var token = await h.StepUpTokenAsync(user);
        Assert.False(await h.Otp.ConsumeStepUpAsync(user.Id + 100, token, default));

        foreach (var pin in h.Db.OneTimePins) pin.TokenExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await h.Db.SaveChangesAsync();

        Assert.False(await h.Otp.ConsumeStepUpAsync(user.Id, token, default));
    }

    [Fact]
    public async Task The_language_can_be_changed_without_a_step_up_but_a_delivery_choice_cannot()
    {
        var (h, user) = await VerifiedUserAsync();

        var language = await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.Language, "en", null, null, null, null, null, null), default);
        var delivery = await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Post", null, null, null, null, null, null), default);

        Assert.True(language.Ok, language.Error);
        Assert.Equal(403, delivery.Status);
        Assert.Equal(DeliveryChannel.Email, (await h.Db.Customers.AsNoTracking().SingleAsync(c => c.Id == user.CustomerId)).PreferredDelivery);
    }

    [Fact]
    public async Task Each_choice_is_stored_with_the_wording_shown_and_a_new_row_for_every_change()
    {
        var (h, user) = await VerifiedUserAsync();

        var first = await h.Consumers.SavePreferenceAsync(user.Id,
            new PreferenceInput(PreferenceKind.DocumentDelivery, "Post", null, null, null, null, null, await h.StepUpTokenAsync(user)), default);
        var second = await h.Consumers.SavePreferenceAsync(user.Id,
            new PreferenceInput(PreferenceKind.DocumentDelivery, "Sms", null, null, null, null, null, await h.StepUpTokenAsync(user)), default);

        Assert.True(first.Ok, first.Error);
        Assert.True(second.Ok, second.Error);
        var records = await h.Db.PreferenceRecords.AsNoTracking().Where(p => p.Kind == PreferenceKind.DocumentDelivery).OrderBy(p => p.Id).ToListAsync();
        Assert.Equal(["Post", "Sms"], records.Select(r => r.Value));
        Assert.All(records, r => Assert.Equal(PreferenceWording.Text(PreferenceKind.DocumentDelivery), r.WordingText));
        Assert.All(records, r => Assert.Equal(PreferenceWording.Version, r.WordingVersion));
        Assert.Equal(DeliveryChannel.Sms, (await h.Db.Customers.AsNoTracking().SingleAsync(c => c.Id == user.CustomerId)).PreferredDelivery);
    }

    [Fact]
    public async Task A_stored_choice_cannot_be_edited()
    {
        var (h, user) = await VerifiedUserAsync();
        await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.Language, "en", null, null, null, null, null, null), default);

        (await h.Db.PreferenceRecords.SingleAsync()).Value = "zu";

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_address_for_notices_updates_the_customer_and_the_notice_address_register()
    {
        var (h, user) = await VerifiedUserAsync();

        var saved = await h.Consumers.SavePreferenceAsync(user.Id,
            new PreferenceInput(PreferenceKind.NoticeAddress, null, "12 Beach Road", "Umhlanga", "Durban", "4319", null, await h.StepUpTokenAsync(user)), default);

        Assert.True(saved.Ok, saved.Error);
        var customer = await h.Db.Customers.AsNoTracking().SingleAsync(c => c.Id == user.CustomerId);
        Assert.Equal("12 Beach Road", customer.AddressLine1);
        Assert.Equal("Durban", customer.City);
        Assert.Equal("12 Beach Road, Umhlanga, Durban, 4319", (await h.Db.NoticeAddresses.AsNoTracking().SingleAsync()).Address);
    }

    [Fact]
    public async Task A_default_notice_choice_needs_an_address_for_registered_mail_and_a_place_for_personal_delivery()
    {
        var (h, user) = await VerifiedUserAsync();

        var noAddress = await h.Consumers.SavePreferenceAsync(user.Id,
            new PreferenceInput(PreferenceKind.Section129Delivery, "RegisteredMail", null, null, null, null, null, await h.StepUpTokenAsync(user)), default);
        Assert.Equal(422, noAddress.Status);

        var noPlace = await h.Consumers.SavePreferenceAsync(user.Id,
            new PreferenceInput(PreferenceKind.Section129Delivery, "PersonalDelivery", null, null, null, null, null, await h.StepUpTokenAsync(user)), default);
        Assert.Equal(422, noPlace.Status);

        var ok = await h.Consumers.SavePreferenceAsync(user.Id,
            new PreferenceInput(PreferenceKind.Section129Delivery, "PersonalDelivery", null, null, null, null, "Reception at my workplace, 5 Main Road", await h.StepUpTokenAsync(user)), default);
        Assert.True(ok.Ok, ok.Error);
        var customer = await h.Db.Customers.AsNoTracking().SingleAsync(c => c.Id == user.CustomerId);
        Assert.Equal(Section129Delivery.PersonalDelivery, customer.Section129Delivery);
        Assert.Equal("Reception at my workplace, 5 Main Road", customer.Section129Location);
    }

    [Fact]
    public async Task A_failed_choice_does_not_use_up_the_step_up_token()
    {
        var (h, user) = await VerifiedUserAsync();
        var token = await h.StepUpTokenAsync(user);

        Assert.Equal(422, (await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Carrier pigeon", null, null, null, null, null, token), default)).Status);

        Assert.True((await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.DocumentDelivery, "Post", null, null, null, null, null, token), default)).Ok);
    }

    [Fact]
    public async Task The_profile_lists_what_is_missing_before_signing_and_empties_as_each_step_is_done()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();

        var before = (await h.Consumers.ProfileAsync(user.Id, default)).Value!;
        Assert.False(before.PreferencesComplete);
        Assert.Equal(4, before.Missing.Count);
        Assert.StartsWith("*********", before.MaskedId);
        Assert.EndsWith(ConsumerHarness.MakeId("900101", 1234)[^4..], before.MaskedId);

        await h.VerifyBothAsync(user);
        await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.NoticeAddress, null, "12 Beach Road", null, "Durban", "4319", null, await h.StepUpTokenAsync(user)), default);
        await h.Consumers.SavePreferenceAsync(user.Id, new PreferenceInput(PreferenceKind.Section129Delivery, "RegisteredMail", null, null, null, null, null, await h.StepUpTokenAsync(user)), default);

        var after = (await h.Consumers.ProfileAsync(user.Id, default)).Value!;
        Assert.True(after.PreferencesComplete);
        Assert.Empty(after.Missing);
        Assert.Equal(2, after.History.Count);
        Assert.True(after.IdentityVerified);
    }

    [Fact]
    public void Every_choice_has_wording_and_only_the_language_skips_the_step_up()
    {
        var wording = ConsumerService.Wording();

        Assert.Equal(Enum.GetValues<PreferenceKind>().Length, wording.Count);
        Assert.All(wording, w => Assert.False(string.IsNullOrWhiteSpace(w.Text)));
        Assert.Equal([PreferenceKind.Language], wording.Where(w => !w.NeedsStepUp).Select(w => w.Kind));
    }
}

public class RecoveryAndLockoutTests
{
    private static AuthController Auth(AppDbContext db) => new(db, new TokenService(Options.Create(new JwtOptions { Key = new string('k', 40) })))
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = Mvc.Services } }
    };

    [Fact]
    public async Task Recovery_gives_the_same_answer_for_an_unknown_account_and_sends_nothing()
    {
        var h = new ConsumerHarness();

        await h.Consumers.StartRecoveryAsync("nobody@example.com", default);

        Assert.Empty(h.Sender.Sent);
        Assert.Equal(422, (await h.Consumers.CompleteRecoveryAsync("nobody@example.com", "123456", "Brand-New-Pass-9", default)).Status);
    }

    [Fact]
    public async Task A_right_code_sets_a_new_password_and_unlocks_the_account()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        h.Sender.Sent.Clear();
        user = await h.Db.Users.SingleAsync(u => u.Id == user.Id);
        user.FailedSignIns = 3;
        user.LockedUntil = DateTime.UtcNow.AddMinutes(10);
        foreach (var pin in h.Db.OneTimePins) pin.CreatedAt = pin.CreatedAt.AddMinutes(-5);
        await h.Db.SaveChangesAsync();

        await h.Consumers.StartRecoveryAsync("Sipho@Example.com", default);
        var code = h.Sender.LastCode();
        var weak = await h.Consumers.CompleteRecoveryAsync("sipho@example.com", code, "weak", default);
        var done = await h.Consumers.CompleteRecoveryAsync("sipho@example.com", code, "Brand-New-Pass-9", default);

        Assert.Equal(422, weak.Status);
        Assert.True(done.Ok, done.Error);
        var saved = await h.Db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.Null(saved.LockedUntil);
        Assert.Equal(0, saved.FailedSignIns);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<AppUser>().VerifyHashedPassword(saved, saved.PasswordHash, "Brand-New-Pass-9"));
        Assert.Equal(422, (await h.Consumers.CompleteRecoveryAsync("sipho@example.com", code, "Another-Pass-77", default)).Status);
    }

    [Fact]
    public async Task Recovery_is_not_offered_for_staff_accounts()
    {
        var h = new ConsumerHarness();
        var staff = new AppUser { Username = "boss@example.com", Email = "boss@example.com", Role = UserRole.Administrator, PasswordHash = "x" };
        h.Db.Users.Add(staff);
        await h.Db.SaveChangesAsync();

        await h.Consumers.StartRecoveryAsync("boss@example.com", default);

        Assert.Empty(h.Sender.Sent);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_even_the_right_password_waits()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        var controller = Auth(h.Db);

        for (var i = 0; i < SignInLockout.MaxFailures; i++)
            Assert.IsType<UnauthorizedObjectResult>((await controller.Login(new LoginRequest { Username = "sipho@example.com", Password = "wrong-password" }, default)).Result);

        var locked = await controller.Login(new LoginRequest { Username = "sipho@example.com", Password = ConsumerHarness.StrongPassword }, default);

        Assert.Equal(StatusCodes.Status429TooManyRequests, Assert.IsType<ObjectResult>(locked.Result).StatusCode);
        Assert.Contains(h.Db.AuditLogs, a => a.Action == "Auth.AccountLocked");

        (await h.Db.Users.SingleAsync(u => u.Id == user.Id)).LockedUntil = DateTime.UtcNow.AddMinutes(-1);
        await h.Db.SaveChangesAsync();
        var ok = await controller.Login(new LoginRequest { Username = "sipho@example.com", Password = ConsumerHarness.StrongPassword }, default);
        Assert.NotNull(ok.Value);
    }

    [Fact]
    public async Task A_correct_sign_in_resets_the_count_of_wrong_passwords()
    {
        var h = new ConsumerHarness();
        var user = await h.RegisterAsync();
        var controller = Auth(h.Db);
        for (var i = 0; i < 3; i++) await controller.Login(new LoginRequest { Username = "sipho@example.com", Password = "wrong-password" }, default);

        await controller.Login(new LoginRequest { Username = "sipho@example.com", Password = ConsumerHarness.StrongPassword }, default);

        Assert.Equal(0, (await h.Db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).FailedSignIns);
    }
}

public class WebsiteSigningRequirementTests
{
    [Fact]
    public async Task A_website_agreement_cannot_be_signed_until_the_default_notice_choice_is_made()
    {
        var consumers = new ConsumerHarness();
        var h = consumers.H;
        var user = await consumers.RegisterAsync();
        await consumers.VerifyBothAsync(user);
        h.Application.Channel = ApplicationChannel.Website;
        await h.Db.SaveChangesAsync();
        var agreement = await h.ApprovedToAgreementAsync();

        var blocked = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);

        Assert.Equal(422, blocked.Status);
        Assert.Contains("default notice", blocked.Error);

        h.Customer.Section129Delivery = Section129Delivery.RegisteredMail;
        await h.Db.SaveChangesAsync();

        // On the website the whole agreement must have been opened and a fresh one-time code is needed (requirement 10.7).
        var unread = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);
        Assert.Equal(422, unread.Status);
        agreement.ViewedInFullAt = DateTime.UtcNow;
        await h.Db.SaveChangesAsync();

        var signed = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi", UserId: user.Id, StepUpToken: await consumers.StepUpTokenAsync(user)), default);
        Assert.True(signed.Ok, signed.Error);
    }

    [Fact]
    public async Task A_staff_made_application_is_not_held_up_by_the_consumer_choices()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();

        var signed = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);

        Assert.True(signed.Ok, signed.Error);
    }
}
