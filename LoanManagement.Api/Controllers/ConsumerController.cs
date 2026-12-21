using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LoanManagement.Api.Controllers;

public record ConsumerRegisterRequest(
    string FirstName, string LastName, string IdNumber, string Mobile, string Email, string Password, string? Language, bool PrivacyAccepted,
    string? Website = null, double? SecondsOnForm = null);
public record UiLanguageRequest(string? Language);
public record RegisterResponse(string Token, DateTime ExpiresAt, string Username, string Role, string? MobileTestCode, string? EmailTestCode);
public record CodeRequest(string? Code);
public record ChannelRequest(bool Mobile);
public record VerifyContactRequest(bool Mobile, string? Code);
public record ContactChangeRequest(string? Mobile, string? Email, string? StepUpToken);
public record PreferenceRequest(PreferenceKind Kind, string? Value, string? Line1, string? Line2, string? City, string? PostalCode, string? Location, string? StepUpToken);
public record RecoveryStartRequest(string? Identifier);
public record RecoveryCompleteRequest(string? Identifier, string? Code, string? NewPassword);
public record DuplicateReviewRequest(bool Confirmed, string? Note);

// Requirement 10.2: the consumer's own account. Sign-up and recovery are public; everything else is for the signed-in applicant.
[Route("api/consumer")]
public class ConsumerController(ConsumerService consumers, ICurrentUser current, TokenService tokens, IBotCheck bots) : ApiControllerBase
{
    private int UserId => current.UserId ?? 0;

    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<ActionResult> Register(ConsumerRegisterRequest r, CancellationToken ct)
    {
        // The honeypot field is hidden from people, so a filled one is a script. The reply does not say what was noticed.
        if (await bots.CheckAsync(new BotSignals(r.Website, r.SecondsOnForm), ct) is not null)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, detail: "We could not process this form. Please check it and try again.");

        var result = await consumers.RegisterAsync(
            new ConsumerRegistration(r.FirstName, r.LastName, r.IdNumber, r.Mobile, r.Email, r.Password, r.Language, r.PrivacyAccepted), ct);
        if (!result.Ok) return Problem(statusCode: result.Status, detail: result.Error);

        var (token, expires) = tokens.CreateToken(result.Value!.User);
        return StatusCode(StatusCodes.Status201Created,
            new RegisterResponse(token, expires, result.Value.User.Username, result.Value.User.Role.ToString(), result.Value.MobileTestCode, result.Value.EmailTestCode));
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("recovery/start")]
    public async Task<ActionResult> StartRecovery(RecoveryStartRequest r, CancellationToken ct)
    {
        await consumers.StartRecoveryAsync(r.Identifier, ct);
        return Ok(new { message = "If there is an account for that email address, we have sent a code to it." });
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("recovery/complete")]
    public async Task<ActionResult> CompleteRecovery(RecoveryCompleteRequest r, CancellationToken ct) =>
        FromResult(await consumers.CompleteRecoveryAsync(r.Identifier, r.Code, r.NewPassword, ct));

    [AllowAnonymous]
    [HttpGet("languages")]
    public async Task<ActionResult> Languages(CancellationToken ct) => Ok(await consumers.LanguagesAsync(ct));

    [AllowAnonymous]
    [HttpGet("wording")]
    public ActionResult Wording() => Ok(ConsumerService.Wording());

    [Authorize(Roles = Roles.Applicant)]
    [HttpGet("profile")]
    public async Task<ActionResult> Profile(CancellationToken ct) => FromResult(await consumers.ProfileAsync(UserId, ct));

    [Authorize(Roles = Roles.Applicant)]
    [EnableRateLimiting("auth")]
    [HttpPost("verify/send")]
    public async Task<ActionResult> SendVerification(ChannelRequest r, CancellationToken ct) => Issued(await consumers.SendVerificationAsync(UserId, r.Mobile, ct));

    [Authorize(Roles = Roles.Applicant)]
    [EnableRateLimiting("auth")]
    [HttpPost("verify")]
    public async Task<ActionResult> Verify(VerifyContactRequest r, CancellationToken ct) => FromResult(await consumers.VerifyContactAsync(UserId, r.Mobile, r.Code, ct));

    [Authorize(Roles = Roles.Applicant)]
    [EnableRateLimiting("auth")]
    [HttpPost("step-up/start")]
    public async Task<ActionResult> StartStepUp(CancellationToken ct) => Issued(await consumers.StartStepUpAsync(UserId, ct));

    [Authorize(Roles = Roles.Applicant)]
    [EnableRateLimiting("auth")]
    [HttpPost("step-up/verify")]
    public async Task<ActionResult> VerifyStepUp(CodeRequest r, CancellationToken ct)
    {
        var result = await consumers.VerifyStepUpAsync(UserId, r.Code, ct);
        return result.Ok ? Ok(new { token = result.Value.Token, expiresAt = result.Value.ExpiresAt }) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [Authorize(Roles = Roles.Applicant)]
    [HttpPut("contact")]
    public async Task<ActionResult> ChangeContact(ContactChangeRequest r, CancellationToken ct)
    {
        var result = await consumers.ChangeContactAsync(UserId, r.Mobile, r.Email, r.StepUpToken, ct);
        return result.Ok ? Ok(new { mobileTestCode = result.Value!.MobileTestCode, emailTestCode = result.Value.EmailTestCode }) : Problem(statusCode: result.Status, detail: result.Error);
    }

    [Authorize(Roles = Roles.Applicant)]
    [HttpPut("ui-language")]
    public async Task<ActionResult> SetUiLanguage(UiLanguageRequest r, CancellationToken ct) =>
        FromResult(await consumers.SetUiLanguageAsync(UserId, r.Language, ct));

    [Authorize(Roles = Roles.Applicant)]
    [HttpPut("preferences")]
    public async Task<ActionResult> SavePreference(PreferenceRequest r, CancellationToken ct) =>
        FromResult(await consumers.SavePreferenceAsync(UserId, new PreferenceInput(r.Kind, r.Value, r.Line1, r.Line2, r.City, r.PostalCode, r.Location, r.StepUpToken), ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("duplicates")]
    public async Task<ActionResult> Duplicates([FromQuery] bool openOnly = true, CancellationToken ct = default) => Ok(await consumers.DuplicatesAsync(openOnly, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("duplicates/{id:int}/review")]
    public async Task<ActionResult> ReviewDuplicate(int id, DuplicateReviewRequest r, CancellationToken ct) =>
        FromResult(await consumers.ReviewDuplicateAsync(id, r.Confirmed, r.Note, ct));

    private ActionResult Issued(ServiceResult<OtpIssued> result) =>
        result.Ok
            ? Ok(new { expiresAt = result.Value!.ExpiresAt, sentTo = result.Value.Destination.Contains('@') ? ContactMask.Email(result.Value.Destination) : ContactMask.Mobile(result.Value.Destination), testCode = result.Value.TestCode })
            : Problem(statusCode: result.Status, detail: result.Error);
}

internal static class ContactMask
{
    public static string Email(string value) => Services.Nca.ContactRules.MaskEmail(value);
    public static string Mobile(string value) => Services.Nca.ContactRules.MaskMobile(value);
}
