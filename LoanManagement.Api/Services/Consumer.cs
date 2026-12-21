using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record IdentityCheck(bool Passed, string Method, string? Notes);

// The identity check against an official source (Home Affairs or a licensed provider). A mock stands in until one is connected.
public interface IIdentityVerifier
{
    bool IsMock { get; }
    Task<IdentityCheck> VerifyAsync(string idNumber, string firstName, string lastName, DateOnly dateOfBirth, CancellationToken ct);
}

public class MockIdentityVerifier : IIdentityVerifier
{
    public bool IsMock => true;

    public Task<IdentityCheck> VerifyAsync(string idNumber, string firstName, string lastName, DateOnly dateOfBirth, CancellationToken ct) =>
        Task.FromResult(new IdentityCheck(SaIdNumber.Parse(idNumber, DateOnly.FromDateTime(DateTime.UtcNow)).IsValid,
            "Simulated identity check (mock, not Home Affairs)", "Format and date of birth only."));
}

public record OtpIssued(DateTime ExpiresAt, string Destination, string? TestCode);

// ---- 10.2 One-time PINs for verifying contact details, extra checks on sensitive changes and account recovery ----

public class OtpService(AppDbContext db, IMessageSender sender, ILendingGate gate)
{
    private static string Subject(OtpPurpose p) => p switch
    {
        OtpPurpose.VerifyMobile or OtpPurpose.VerifyEmail => "Your verification code",
        OtpPurpose.StepUp => "Your security code",
        _ => "Your account recovery code"
    };

    private static string Body(OtpPurpose p, string code) =>
        $"Your code is {code}. It works for {OtpRules.ValidMinutes} minutes. {(p == OtpPurpose.Recovery ? "If you did not ask to reset your password, ignore this message. " : "")}" +
        "Never share this code. We will never ask for your PIN, your bank password or your bank card.";

    // Sends a new code and cancels any earlier one for the same purpose. The code itself is never stored.
    // With alsoSms the same code also goes to the customer's phone.
    public async Task<ServiceResult<OtpIssued>> IssueAsync(
        AppUser user, OtpPurpose purpose, DeliveryChannel channel, string destination, Customer recipient, CancellationToken ct, bool alsoSms = false)
    {
        var now = DateTime.UtcNow;
        var recent = await db.OneTimePins.Where(o => o.UserId == user.Id && o.Purpose == purpose && o.CreatedAt > now.AddHours(-1))
            .OrderByDescending(o => o.CreatedAt).ToListAsync(ct);
        if (recent.Count > 0 && recent[0].CreatedAt > now.AddSeconds(-OtpRules.ResendSeconds))
            return ServiceResult<OtpIssued>.Fail("Wait a minute before asking for another code.", 429);
        if (recent.Count >= OtpRules.MaxPerHour)
            return ServiceResult<OtpIssued>.Fail("Too many codes were requested. Try again in an hour.", 429);

        foreach (var open in await db.OneTimePins.Where(o => o.UserId == user.Id && o.Purpose == purpose && o.ConsumedAt == null).ToListAsync(ct))
            open.ConsumedAt = now;

        var code = OtpRules.NewCode();
        var salt = OtpRules.NewSalt();
        db.OneTimePins.Add(new OneTimePin
        {
            UserId = user.Id, Purpose = purpose, Channel = channel, Destination = destination, Salt = salt, CodeHash = OtpRules.Hash(code, salt),
            CreatedAt = now, ExpiresAt = now.AddMinutes(OtpRules.ValidMinutes)
        });
        db.Audit("Otp.Issued", user, $"{purpose} by {channel} to {(channel == DeliveryChannel.Email ? ContactRules.MaskEmail(destination) : ContactRules.MaskMobile(destination))}");
        await db.SaveChangesAsync(ct);

        await sender.SendAsync(channel, recipient, Subject(purpose), Body(purpose, code), ct);
        if (alsoSms && channel != DeliveryChannel.Sms && !string.IsNullOrEmpty(recipient.Phone))
            await sender.SendAsync(DeliveryChannel.Sms, recipient, Subject(purpose), Body(purpose, code), ct);

        // In test mode the mock sender sends nothing, so the code is returned to let the flow be tried end to end.
        var testCode = sender.IsMock && (await gate.EvaluateAsync(ct)).IsTest ? code : null;
        return ServiceResult<OtpIssued>.Success(new OtpIssued(now.AddMinutes(OtpRules.ValidMinutes), destination, testCode));
    }

    public async Task<ServiceResult<OneTimePin>> VerifyAsync(int userId, OtpPurpose purpose, string? code, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var pin = await db.OneTimePins.Where(o => o.UserId == userId && o.Purpose == purpose && o.ConsumedAt == null && o.VerifiedAt == null)
            .OrderByDescending(o => o.CreatedAt).FirstOrDefaultAsync(ct);
        if (pin is null) return ServiceResult<OneTimePin>.Fail("There is no code waiting. Ask for a new one.", 422);
        if (pin.ExpiresAt <= now)
        {
            pin.ConsumedAt = now;
            await db.SaveChangesAsync(ct);
            return ServiceResult<OneTimePin>.Fail("The code has expired. Ask for a new one.", 422);
        }

        if (string.IsNullOrWhiteSpace(code) || !OtpRules.Matches(code, pin.Salt, pin.CodeHash))
        {
            pin.Attempts++;
            var left = OtpRules.MaxAttempts - pin.Attempts;
            if (left <= 0) pin.ConsumedAt = now;
            await db.SaveChangesAsync(ct);
            return ServiceResult<OneTimePin>.Fail(left <= 0 ? "Too many wrong codes. Ask for a new one." : $"That code is not right. You have {left} {(left == 1 ? "try" : "tries")} left.", 422);
        }

        pin.VerifiedAt = now;
        if (purpose != OtpPurpose.StepUp) pin.ConsumedAt = now;
        await db.SaveChangesAsync(ct);
        return ServiceResult<OneTimePin>.Success(pin);
    }

    // A correct step-up code is exchanged for a token that works once, for a short time.
    public async Task<ServiceResult<(string Token, DateTime ExpiresAt)>> VerifyStepUpAsync(int userId, string? code, CancellationToken ct)
    {
        var result = await VerifyAsync(userId, OtpPurpose.StepUp, code, ct);
        if (!result.Ok) return ServiceResult<(string, DateTime)>.Fail(result.Error!, result.Status);

        var token = OtpRules.NewToken();
        result.Value!.TokenHash = OtpRules.TokenHash(token);
        result.Value.TokenExpiresAt = DateTime.UtcNow.AddMinutes(OtpRules.StepUpTokenMinutes);
        await db.SaveChangesAsync(ct);
        return ServiceResult<(string, DateTime)>.Success((token, result.Value.TokenExpiresAt.Value));
    }

    public async Task<bool> ConsumeStepUpAsync(int userId, string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        var hash = OtpRules.TokenHash(token.Trim());
        var now = DateTime.UtcNow;
        var pin = await db.OneTimePins.FirstOrDefaultAsync(
            o => o.UserId == userId && o.Purpose == OtpPurpose.StepUp && o.TokenHash == hash && o.ConsumedAt == null && o.TokenExpiresAt > now, ct);
        if (pin is null) return false;
        pin.ConsumedAt = now;
        await db.SaveChangesAsync(ct);
        return true;
    }
}

public record ConsumerRegistration(
    string FirstName, string LastName, string IdNumber, string Mobile, string Email, string Password, string? Language, bool PrivacyAccepted);

public record RegisterOutcome(AppUser User, string? MobileTestCode, string? EmailTestCode);

public record PreferenceInput(
    PreferenceKind Kind, string? Value, string? Line1, string? Line2, string? City, string? PostalCode, string? Location, string? StepUpToken);

public record PreferenceView(PreferenceKind Kind, string Value, string? Detail, string WordingVersion, DateTime RecordedAt);

public record ConsumerProfile(
    int CustomerId, string FirstName, string LastName, string MaskedId, string Email, string Mobile, bool EmailVerified, bool MobileVerified,
    bool IdentityVerified, string Language, DeliveryChannel DocumentDelivery, string? NoticeAddress, string? NoticeEmail,
    Section129Delivery Section129, string? Section129Location, bool PreferencesComplete, IReadOnlyList<string> Missing, IReadOnlyList<PreferenceView> History,
    string UiLanguage = "en");

public record UiLanguageResult(string UiLanguage, string DocumentLanguage, bool DocumentLanguageChanged, string Message);

public record WordingView(PreferenceKind Kind, string Text, string Version, bool NeedsStepUp);

// ---- 10.2 Consumer registration, preferences, step-up checks, recovery and duplicate review ----

public class ConsumerService(
    AppDbContext db, OtpService otp, IIdentityVerifier verifier, ILendingGate gate, ICurrentUser user, FraudService? fraud = null, IChannelContext? channels = null)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // The languages the screens are translated into (10.12). Documents also need approved templates in that language.
    public static readonly string[] UiLanguages = ["en", "zu", "af"];

    private string ChannelName => (channels?.Channel ?? ApplicationChannel.Website).ToString();

    private static readonly ServiceResult<RegisterOutcome> Generic = ServiceResult<RegisterOutcome>.Fail(
        "We could not create an account with these details. If you already have an account, use \"Forgot your password\". Otherwise contact us.", 409);

    // The languages a consumer can choose: those for which the quotation and agreement have approved templates.
    public async Task<List<string>> LanguagesAsync(CancellationToken ct)
    {
        var languages = await db.DocumentTemplates.AsNoTracking().Where(t => t.Status == TemplateStatus.Approved).Select(t => t.Language).Distinct().ToListAsync(ct);
        if (!languages.Contains("en")) languages.Add("en");
        return languages.OrderBy(l => l).ToList();
    }

    public async Task<ServiceResult<RegisterOutcome>> RegisterAsync(ConsumerRegistration r, CancellationToken ct)
    {
        var first = r.FirstName?.Trim() ?? "";
        var last = r.LastName?.Trim() ?? "";
        if (first.Length is 0 or > 100 || last.Length is 0 or > 100) return Bad("Enter your first name and your surname.");
        if (!r.PrivacyAccepted) return Bad("Please confirm that you have read the privacy notice.");

        var id = r.IdNumber?.Trim() ?? "";
        var info = SaIdNumber.Parse(id, Today);
        if (id.Length != 13 || !id.All(char.IsAsciiDigit) || !info.IsValid) return Bad(info.Error ?? "Enter your 13 digit South African identity number.");
        if (!SaIdNumber.IsAdult(info.DateOfBirth!.Value, Today)) return Bad("You must be at least 18 years old to apply.");

        var mobile = ContactRules.NormaliseMobile(r.Mobile);
        if (mobile is null) return Bad("Enter a South African cell phone number, for example 082 123 4567.");
        var email = ContactRules.NormaliseEmail(r.Email);
        if (email is null) return Bad("Enter a valid email address.");
        if (PasswordPolicy.Check(r.Password, first, last, email, id) is { Count: > 0 } problems) return Bad(string.Join(" ", problems));

        var language = (r.Language ?? "en").Trim().ToLowerInvariant();
        if (!(await LanguagesAsync(ct)).Contains(language)) return Bad("That language is not available yet.");

        // One person, one account. The reply does not say which detail matched.
        if (await db.Users.AnyAsync(u => u.Username == email || u.Email == email, ct)
            || await db.Customers.AnyAsync(c => c.NationalIdNumber == id || c.Email == email, ct))
            return Generic;

        var customer = new Customer
        {
            FirstName = first, LastName = last, Email = email, Phone = mobile, DateOfBirth = info.DateOfBirth!.Value, NationalIdNumber = id,
            PreferredLanguage = language, IsNaturalPerson = true
        };
        var account = new AppUser { Username = email, Email = email, Phone = mobile, Role = UserRole.Applicant, Customer = customer };
        account.PasswordHash = new PasswordHasher<AppUser>().HashPassword(account, r.Password);
        db.Customers.Add(customer);
        db.Users.Add(account);
        db.Audit("Consumer.Registered", customer, $"{first} {last}; website");
        await db.SaveChangesAsync(ct);

        db.ConsentRecords.Add(new ConsentRecord { CustomerId = customer.Id, Purpose = "Privacy notice", Granted = true, TextVersion = PreferenceWording.Version, RecordedBy = email });
        await RecordIdentityAsync(customer, ct);
        await FlagDuplicatesAsync(customer, ct);
        await db.SaveChangesAsync(ct);

        var mobileCode = await otp.IssueAsync(account, OtpPurpose.VerifyMobile, DeliveryChannel.Sms, mobile, customer, ct);
        var emailCode = await otp.IssueAsync(account, OtpPurpose.VerifyEmail, DeliveryChannel.Email, email, customer, ct);
        return ServiceResult<RegisterOutcome>.Success(new RegisterOutcome(account, mobileCode.Value?.TestCode, emailCode.Value?.TestCode));
    }

    private static ServiceResult<RegisterOutcome> Bad(string message) => ServiceResult<RegisterOutcome>.Fail(message, 422);

    // The check is recorded only when it came from a real source or the system is in test mode. A mock result is never
    // allowed to stand in for a real identity check in production.
    private async Task RecordIdentityAsync(Customer customer, CancellationToken ct)
    {
        if (verifier.IsMock && !(await gate.EvaluateAsync(ct)).IsTest) return;
        var check = await verifier.VerifyAsync(customer.NationalIdNumber, customer.FirstName, customer.LastName, customer.DateOfBirth, ct);
        db.IdentityVerifications.Add(new IdentityVerification
        {
            Customer = customer, Method = check.Method, Result = check.Passed ? VerificationResult.Passed : VerificationResult.Failed,
            VerifiedBy = "website", Notes = check.Notes
        });
    }

    // Another customer with the same mobile number may be the same person. A staff member decides.
    private async Task FlagDuplicatesAsync(Customer customer, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(customer.Phone)) return;
        foreach (var other in await db.Customers.AsNoTracking().Where(c => c.Id != customer.Id && c.Phone == customer.Phone).ToListAsync(ct))
        {
            if (await db.DuplicateCandidates.AnyAsync(d => d.Reason == DuplicateReason.Phone
                    && ((d.CustomerId == customer.Id && d.OtherCustomerId == other.Id) || (d.CustomerId == other.Id && d.OtherCustomerId == customer.Id)), ct)) continue;
            db.DuplicateCandidates.Add(new DuplicateCandidate
            {
                CustomerId = customer.Id, OtherCustomerId = other.Id, Reason = DuplicateReason.Phone,
                Detail = $"Both records use the mobile number {ContactRules.MaskMobile(customer.Phone)}."
            });
        }
    }

    // ---- Verifying the mobile number and the email address ----

    private async Task<(AppUser User, Customer Customer)?> LoadAsync(int userId, CancellationToken ct)
    {
        var account = await db.Users.Include(u => u.Customer).FirstOrDefaultAsync(u => u.Id == userId, ct);
        return account?.Customer is null ? null : (account, account.Customer);
    }

    public async Task<ServiceResult<OtpIssued>> SendVerificationAsync(int userId, bool mobile, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<OtpIssued>.Fail("Account not found.", 404);
        var (account, customer) = who;
        if (mobile)
        {
            if (account.PhoneVerifiedAt is not null) return ServiceResult<OtpIssued>.Fail("Your mobile number is already verified.");
            return await otp.IssueAsync(account, OtpPurpose.VerifyMobile, DeliveryChannel.Sms, account.Phone ?? "", customer, ct);
        }
        if (account.EmailVerifiedAt is not null) return ServiceResult<OtpIssued>.Fail("Your email address is already verified.");
        return await otp.IssueAsync(account, OtpPurpose.VerifyEmail, DeliveryChannel.Email, account.Email ?? "", customer, ct);
    }

    public async Task<ServiceResult<bool>> VerifyContactAsync(int userId, bool mobile, string? code, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<bool>.Fail("Account not found.", 404);
        var (account, _) = who;
        var result = await otp.VerifyAsync(userId, mobile ? OtpPurpose.VerifyMobile : OtpPurpose.VerifyEmail, code, ct);
        if (!result.Ok) return ServiceResult<bool>.Fail(result.Error!, result.Status);

        // A code sent to an old number cannot prove a new one.
        var current = mobile ? account.Phone : account.Email;
        if (!string.Equals(result.Value!.Destination, current, StringComparison.OrdinalIgnoreCase))
            return ServiceResult<bool>.Fail("That code was sent to a different number or address. Ask for a new one.", 422);

        if (mobile) account.PhoneVerifiedAt = DateTime.UtcNow; else account.EmailVerifiedAt = DateTime.UtcNow;
        db.Audit(mobile ? "Consumer.MobileVerified" : "Consumer.EmailVerified", account, account.Username);
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Success(true);
    }

    // ---- The extra check for sensitive changes ----

    public async Task<ServiceResult<OtpIssued>> StartStepUpAsync(int userId, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<OtpIssued>.Fail("Account not found.", 404);
        var (account, customer) = who;
        if (account.PhoneVerifiedAt is not null) return await otp.IssueAsync(account, OtpPurpose.StepUp, DeliveryChannel.Sms, account.Phone ?? "", customer, ct);
        if (account.EmailVerifiedAt is not null) return await otp.IssueAsync(account, OtpPurpose.StepUp, DeliveryChannel.Email, account.Email ?? "", customer, ct);
        return ServiceResult<OtpIssued>.Fail("Verify your cell phone number or your email address first.", 422);
    }

    public Task<ServiceResult<(string Token, DateTime ExpiresAt)>> VerifyStepUpAsync(int userId, string? code, CancellationToken ct) =>
        otp.VerifyStepUpAsync(userId, code, ct);

    // ---- Contact details ----

    // Changing a contact detail needs a step-up check. The new detail must be verified before it counts.
    public async Task<ServiceResult<RegisterOutcome>> ChangeContactAsync(int userId, string? mobileInput, string? emailInput, string? stepUpToken, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<RegisterOutcome>.Fail("Account not found.", 404);
        var (account, customer) = who;

        var mobile = string.IsNullOrWhiteSpace(mobileInput) ? null : ContactRules.NormaliseMobile(mobileInput);
        var email = string.IsNullOrWhiteSpace(emailInput) ? null : ContactRules.NormaliseEmail(emailInput);
        if (!string.IsNullOrWhiteSpace(mobileInput) && mobile is null) return Bad("Enter a South African cell phone number, for example 082 123 4567.");
        if (!string.IsNullOrWhiteSpace(emailInput) && email is null) return Bad("Enter a valid email address.");
        if (mobile is null && email is null) return Bad("Give a new cell phone number or a new email address.");
        if (email is not null && email != account.Email
            && (await db.Users.AnyAsync(u => u.Id != userId && (u.Email == email || u.Username == email), ct) || await db.Customers.AnyAsync(c => c.Id != customer.Id && c.Email == email, ct)))
            return Bad("We could not use that email address. Try another one.");

        if (!await otp.ConsumeStepUpAsync(userId, stepUpToken, ct))
            return ServiceResult<RegisterOutcome>.Fail("Confirm it is you with a security code first.", 403);

        var phoneChanged = false;
        var emailChanged = false;
        if (mobile is not null && mobile != account.Phone)
        {
            account.Phone = mobile;
            account.PhoneVerifiedAt = null;
            customer.Phone = mobile;
            phoneChanged = true;
            await FlagDuplicatesAsync(customer, ct);
        }
        if (email is not null && email != account.Email)
        {
            account.Email = email;
            account.EmailVerifiedAt = null;
            customer.Email = email;
            emailChanged = true;
        }
        customer.UpdatedAt = DateTime.UtcNow;
        db.Audit("Consumer.ContactChanged", customer, "Contact details changed with a step-up check");
        await db.SaveChangesAsync(ct);
        if (fraud is not null && (phoneChanged || emailChanged)) await fraud.CheckDetailsChangeAsync(customer.Id, FraudRules.ContactChange, ct);

        string? mobileCode = null, emailCode = null;
        if (phoneChanged) mobileCode = (await otp.IssueAsync(account, OtpPurpose.VerifyMobile, DeliveryChannel.Sms, account.Phone!, customer, ct)).Value?.TestCode;
        if (emailChanged) emailCode = (await otp.IssueAsync(account, OtpPurpose.VerifyEmail, DeliveryChannel.Email, account.Email!, customer, ct)).Value?.TestCode;
        return ServiceResult<RegisterOutcome>.Success(new RegisterOutcome(account, mobileCode, emailCode));
    }

    // ---- Preferences, each one stored with the wording shown and the time ----

    public static IReadOnlyList<WordingView> Wording() =>
        Enum.GetValues<PreferenceKind>().Select(k => new WordingView(k, PreferenceWording.Text(k), PreferenceWording.Version, PreferenceWording.NeedsStepUp(k))).ToList();

    public async Task<ServiceResult<PreferenceView>> SavePreferenceAsync(int userId, PreferenceInput input, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<PreferenceView>.Fail("Account not found.", 404);
        var (account, customer) = who;

        string value;
        string? detail = null;
        switch (input.Kind)
        {
            case PreferenceKind.Language:
                value = (input.Value ?? "").Trim().ToLowerInvariant();
                if (!(await LanguagesAsync(ct)).Contains(value)) return ServiceResult<PreferenceView>.Fail("That language is not available yet.", 422);
                break;
            case PreferenceKind.DocumentDelivery:
                if (!Enum.TryParse<DeliveryChannel>(input.Value, true, out var channel) || !PreferenceWording.DocumentChannels.Contains(channel))
                    return ServiceResult<PreferenceView>.Fail("Choose email, SMS, post or collecting documents in person.", 422);
                value = channel.ToString();
                break;
            case PreferenceKind.NoticeAddress:
                if (string.IsNullOrWhiteSpace(input.Line1) || string.IsNullOrWhiteSpace(input.City) || string.IsNullOrWhiteSpace(input.PostalCode))
                    return ServiceResult<PreferenceView>.Fail("Give the street address, the town or city and the postal code.", 422);
                value = string.Join(", ", new[] { input.Line1, input.Line2, input.City, input.PostalCode }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
                break;
            case PreferenceKind.NoticeEmail:
                value = ContactRules.NormaliseEmail(input.Value) ?? "";
                if (value.Length == 0) return ServiceResult<PreferenceView>.Fail("Enter a valid email address.", 422);
                break;
            case PreferenceKind.Section129Delivery:
                if (!Enum.TryParse<Section129Delivery>(input.Value, true, out var method) || method == Section129Delivery.NotSet)
                    return ServiceResult<PreferenceView>.Fail("Choose registered mail or personal delivery.", 422);
                if (method == Section129Delivery.PersonalDelivery && string.IsNullOrWhiteSpace(input.Location))
                    return ServiceResult<PreferenceView>.Fail("Give the place where an adult can receive the notice.", 422);
                if (method == Section129Delivery.RegisteredMail && string.IsNullOrWhiteSpace(customer.AddressLine1))
                    return ServiceResult<PreferenceView>.Fail("Give your address for notices first, so we know where to post it.", 422);
                value = method.ToString();
                detail = method == Section129Delivery.PersonalDelivery ? input.Location!.Trim() : null;
                break;
            default:
                return ServiceResult<PreferenceView>.Fail("Unknown choice.", 422);
        }

        if (PreferenceWording.NeedsStepUp(input.Kind) && !await otp.ConsumeStepUpAsync(userId, input.StepUpToken, ct))
            return ServiceResult<PreferenceView>.Fail("Confirm it is you with a security code first.", 403);

        switch (input.Kind)
        {
            case PreferenceKind.Language: customer.PreferredLanguage = value; break;
            case PreferenceKind.DocumentDelivery: customer.PreferredDelivery = Enum.Parse<DeliveryChannel>(value); break;
            case PreferenceKind.NoticeEmail: customer.NoticeEmail = value; break;
            case PreferenceKind.NoticeAddress:
                customer.AddressLine1 = input.Line1!.Trim();
                customer.AddressLine2 = input.Line2?.Trim();
                customer.City = input.City!.Trim();
                customer.PostalCode = input.PostalCode!.Trim();
                db.NoticeAddresses.Add(new NoticeAddress { Customer = customer, Address = value, Source = AddressSource.WrittenRequest, RecordedBy = account.Username });
                break;
            case PreferenceKind.Section129Delivery:
                customer.Section129Delivery = Enum.Parse<Section129Delivery>(value);
                customer.Section129Location = detail;
                customer.Section129PreferenceOn = Today;
                break;
        }

        var record = new PreferenceRecord
        {
            CustomerId = customer.Id, Kind = input.Kind, Value = value, Detail = detail, WordingVersion = PreferenceWording.Version,
            WordingText = PreferenceWording.Text(input.Kind), Channel = ChannelName, RecordedBy = account.Username
        };
        db.PreferenceRecords.Add(record);
        customer.UpdatedAt = DateTime.UtcNow;
        db.Audit("Consumer.PreferenceSaved", customer, $"{input.Kind}: {(input.Kind == PreferenceKind.NoticeAddress ? "address changed" : value)}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<PreferenceView>.Success(new PreferenceView(record.Kind, record.Value, record.Detail, record.WordingVersion, record.RecordedAt));
    }

    // What must still be filled in before the first agreement can be signed on the website.
    public static List<string> MissingBeforeSigning(Customer customer, AppUser? account)
    {
        var missing = new List<string>();
        if (account is not null && account.PhoneVerifiedAt is null) missing.Add("Verify your cell phone number.");
        if (account is not null && account.EmailVerifiedAt is null) missing.Add("Verify your email address.");
        if (string.IsNullOrWhiteSpace(customer.AddressLine1) || string.IsNullOrWhiteSpace(customer.City)) missing.Add("Give your address for notices.");
        if (customer.Section129Delivery == Section129Delivery.NotSet) missing.Add("Choose how a default notice must be delivered.");
        return missing;
    }

    public async Task<ServiceResult<ConsumerProfile>> ProfileAsync(int userId, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<ConsumerProfile>.Fail("Account not found.", 404);
        var (account, c) = who;
        var history = await db.PreferenceRecords.AsNoTracking().Where(p => p.CustomerId == c.Id).OrderByDescending(p => p.RecordedAt).ThenByDescending(p => p.Id).ToListAsync(ct);
        var address = await db.NoticeAddresses.AsNoTracking().Where(a => a.CustomerId == c.Id).OrderByDescending(a => a.RecordedAt).Select(a => a.Address).FirstOrDefaultAsync(ct);
        var verified = await db.IdentityVerifications.AsNoTracking().AnyAsync(v => v.CustomerId == c.Id && v.Result == VerificationResult.Passed, ct);
        var missing = MissingBeforeSigning(c, account);

        return ServiceResult<ConsumerProfile>.Success(new ConsumerProfile(
            c.Id, c.FirstName, c.LastName, c.NationalIdNumber.Length > 4 ? new string('*', c.NationalIdNumber.Length - 4) + c.NationalIdNumber[^4..] : "****",
            account.Email ?? c.Email, account.Phone ?? c.Phone ?? "", account.EmailVerifiedAt is not null, account.PhoneVerifiedAt is not null, verified,
            c.PreferredLanguage, c.PreferredDelivery, address, c.NoticeEmail, c.Section129Delivery, c.Section129Location, missing.Count == 0, missing,
            history.Select(h => new PreferenceView(h.Kind, h.Value, h.Detail, h.WordingVersion, h.RecordedAt)).ToList(), account.UiLanguage));
    }

    // The language the screens are shown in. It needs no step-up check. When the company also has approved documents in that
    // language, the document language follows (and is recorded like any other preference); otherwise documents stay as they were.
    public async Task<ServiceResult<UiLanguageResult>> SetUiLanguageAsync(int userId, string? language, CancellationToken ct)
    {
        if (await LoadAsync(userId, ct) is not { } who) return ServiceResult<UiLanguageResult>.Fail("Account not found.", 404);
        var (account, customer) = who;
        var code = (language ?? "").Trim().ToLowerInvariant();
        if (!UiLanguages.Contains(code)) return ServiceResult<UiLanguageResult>.Fail("That language is not available yet.", 422);

        account.UiLanguage = code;
        db.Audit("Consumer.UiLanguageChanged", account, code);

        var documentChanged = false;
        if (customer.PreferredLanguage != code && (await LanguagesAsync(ct)).Contains(code))
        {
            customer.PreferredLanguage = code;
            customer.UpdatedAt = DateTime.UtcNow;
            db.PreferenceRecords.Add(new PreferenceRecord
            {
                CustomerId = customer.Id, Kind = PreferenceKind.Language, Value = code, WordingVersion = PreferenceWording.Version,
                WordingText = PreferenceWording.Text(PreferenceKind.Language), Channel = ChannelName, RecordedBy = account.Username
            });
            documentChanged = true;
        }
        await db.SaveChangesAsync(ct);

        var message = documentChanged || customer.PreferredLanguage == code
            ? "Your language is saved. Your documents will use it."
            : "Your language is saved for the screens. Your documents stay in " + customer.PreferredLanguage + " until we have approved documents in your language.";
        return ServiceResult<UiLanguageResult>.Success(new UiLanguageResult(code, customer.PreferredLanguage, documentChanged, message));
    }

    // ---- Account recovery ----

    // The answer is always the same, so nobody can use this to find out who has an account. Staff accounts are not
    // recovered this way; an administrator resets them.
    public async Task StartRecoveryAsync(string? identifier, CancellationToken ct)
    {
        var key = (identifier ?? "").Trim().ToLowerInvariant();
        if (key.Length == 0) return;
        var account = await db.Users.Include(u => u.Customer).FirstOrDefaultAsync(u => u.Role == UserRole.Applicant && u.Customer != null && (u.Username == key || u.Email == key), ct);
        if (account?.Customer is null || string.IsNullOrEmpty(account.Email)) return;

        await otp.IssueAsync(account, OtpPurpose.Recovery, DeliveryChannel.Email, account.Email, account.Customer, ct, alsoSms: account.PhoneVerifiedAt is not null);
    }

    public async Task<ServiceResult<bool>> CompleteRecoveryAsync(string? identifier, string? code, string? newPassword, CancellationToken ct)
    {
        var key = (identifier ?? "").Trim().ToLowerInvariant();
        var account = key.Length == 0 ? null
            : await db.Users.FirstOrDefaultAsync(u => u.Role == UserRole.Applicant && (u.Username == key || u.Email == key), ct);
        if (account is null) return ServiceResult<bool>.Fail("The code is not right or has expired.", 422);

        if (PasswordPolicy.Check(newPassword, account.Username, account.Email) is { Count: > 0 } problems)
            return ServiceResult<bool>.Fail(string.Join(" ", problems), 422);

        var result = await otp.VerifyAsync(account.Id, OtpPurpose.Recovery, code, ct);
        if (!result.Ok) return ServiceResult<bool>.Fail(result.Error!, result.Status);

        account.PasswordHash = new PasswordHasher<AppUser>().HashPassword(account, newPassword!);
        account.FailedSignIns = 0;
        account.LockedUntil = null;
        db.Audit("Consumer.PasswordReset", account, account.Username);
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Success(true);
    }

    // ---- Duplicate review (staff) ----

    public async Task<List<DuplicateCandidate>> DuplicatesAsync(bool openOnly, CancellationToken ct) =>
        await db.DuplicateCandidates.AsNoTracking().Where(d => !openOnly || d.Status == DuplicateStatus.Open).OrderByDescending(d => d.DetectedAt).Take(200).ToListAsync(ct);

    // Confirming a duplicate records the decision. Merging two records moves loans and documents between people, so it
    // is a separate, careful step that is not done automatically.
    public async Task<ServiceResult<DuplicateCandidate>> ReviewDuplicateAsync(int id, bool confirmed, string? note, CancellationToken ct)
    {
        var item = await db.DuplicateCandidates.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (item is null) return ServiceResult<DuplicateCandidate>.Fail("Item does not exist.", 404);
        if (item.Status != DuplicateStatus.Open) return ServiceResult<DuplicateCandidate>.Fail("Already reviewed.");
        if (string.IsNullOrWhiteSpace(note)) return ServiceResult<DuplicateCandidate>.Fail("Say what you checked.", 422);

        item.Status = confirmed ? DuplicateStatus.Confirmed : DuplicateStatus.Dismissed;
        item.ReviewedBy = user.Username;
        item.ReviewedAt = DateTime.UtcNow;
        item.Note = note.Trim();
        db.Audit("Consumer.DuplicateReviewed", item, item.Status.ToString(), note);
        await db.SaveChangesAsync(ct);
        return ServiceResult<DuplicateCandidate>.Success(item);
    }
}
