using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

public record PremisesRequest(string Name, string Address);

[Route("api/registration")]
public class RegistrationController(AppDbContext db, ILendingGate gate, ICurrentUser user, CertificateService certificates) : ApiControllerBase
{
    // Any signed-in user: drives the TEST banner and shows the registration number.
    [HttpGet("status")]
    public async Task<ActionResult<LendingStatusResponse>> GetStatus(CancellationToken ct)
    {
        var registration = await Load(ct, track: false);
        return LendingStatusResponse.From(await gate.EvaluateAsync(ct), registration.EmergencyStop);
    }

    [Authorize(Roles = Roles.Staff)]
    [HttpGet]
    public async Task<ActionResult<RegistrationResponse>> Get(CancellationToken ct) => await Present(ct);

    [Authorize(Roles = Roles.Compliance)]
    [HttpPut]
    public async Task<ActionResult<RegistrationResponse>> Update(RegistrationUpdateRequest request, CancellationToken ct)
    {
        var registration = await Load(ct);
        var status = request.Status!.Value;

        if (status == RegistrationStatus.Registered)
        {
            if (string.IsNullOrWhiteSpace(request.RegistrationNumber))
                return Invalid(nameof(request.RegistrationNumber), "The registration number is required once registered.");
            if (request.CertificateIssueDate is null)
                return Invalid(nameof(request.CertificateIssueDate), "The certificate issue date is required once registered.");
        }

        var before = registration.Status;
        registration.Status = status;
        registration.RegistrationNumber = request.RegistrationNumber?.Trim();
        registration.CertificateIssueDate = request.CertificateIssueDate;
        registration.RegisteredActivities = request.RegisteredActivities?.Trim();
        registration.Conditions = request.Conditions?.Trim();

        // The override only makes sense while the status is "applied"; any other status clears it.
        if (status != RegistrationStatus.Applied) ClearOverride(registration);

        Touch(registration);
        db.Audit("Registration.StatusChanged", registration,
            $"{before} -> {status}; number {registration.RegistrationNumber ?? "none"}", request.Reason);
        await db.SaveChangesAsync(ct);
        return await Present(ct);
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("sandbox")]
    public async Task<ActionResult<RegistrationResponse>> SetSandbox(SwitchRequest request, CancellationToken ct)
    {
        var registration = await Load(ct);
        registration.SandboxMode = request.Enabled!.Value;
        Touch(registration);
        db.Audit(registration.SandboxMode ? "Registration.SandboxOn" : "Registration.SandboxOff", registration,
            null, request.Reason);
        await db.SaveChangesAsync(ct);
        return await Present(ct);
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("emergency-stop")]
    public async Task<ActionResult<RegistrationResponse>> SetEmergencyStop(SwitchRequest request, CancellationToken ct)
    {
        var registration = await Load(ct);
        var on = request.Enabled!.Value;
        registration.EmergencyStop = on;
        registration.EmergencyStopReason = on ? request.Reason.Trim() : null;
        registration.EmergencyStopAt = on ? DateTime.UtcNow : null;
        Touch(registration);
        db.Audit(on ? "Registration.EmergencyStopOn" : "Registration.EmergencyStopOff", registration, null, request.Reason);
        await db.SaveChangesAsync(ct);
        return await Present(ct);
    }

    // Only a compliance officer may let the "applied" status unlock production lending, and the legal advice
    // relied on has to be recorded.
    [Authorize(Roles = Roles.ComplianceOfficer)]
    [HttpPost("applied-override")]
    public async Task<ActionResult<RegistrationResponse>> SetAppliedOverride(AppliedOverrideRequest request, CancellationToken ct)
    {
        var registration = await Load(ct);
        var on = request.Enabled!.Value;

        if (on)
        {
            if (registration.Status != RegistrationStatus.Applied)
                return ConflictProblem("The override only applies while the registration status is Applied.");
            if (string.IsNullOrWhiteSpace(request.LegalAdvice))
                return Invalid(nameof(request.LegalAdvice), "Record the legal advice that is being relied on.");

            registration.AppliedOverride = true;
            registration.AppliedOverrideLegalAdvice = request.LegalAdvice.Trim();
            registration.AppliedOverrideBy = user.Username;
            registration.AppliedOverrideAt = DateTime.UtcNow;
        }
        else
        {
            ClearOverride(registration);
        }

        Touch(registration);
        db.Audit(on ? "Registration.OverrideOn" : "Registration.OverrideOff", registration, null, request.LegalAdvice);
        await db.SaveChangesAsync(ct);
        return await Present(ct);
    }

    private static void ClearOverride(LendingRegistration registration)
    {
        registration.AppliedOverride = false;
        registration.AppliedOverrideLegalAdvice = null;
        registration.AppliedOverrideBy = null;
        registration.AppliedOverrideAt = null;
    }

    // ---- The certificate of registration and where it is displayed (9.7) ----

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("certificate")]
    public async Task<ActionResult> CurrentCertificate(CancellationToken ct) =>
        await certificates.CurrentAsync(ct) is { } certificate ? Ok(certificate) : NotFound();

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("certificate/file")]
    public async Task<ActionResult> CertificateFile(CancellationToken ct)
    {
        var certificate = await db.RegistrationCertificates.AsNoTracking().OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);
        if (certificate is null) return NotFound();
        db.AuditRead("RegistrationCertificate", certificate.Id, "Certificate downloaded");
        await db.SaveChangesAsync(ct);
        return File(certificate.Content, certificate.ContentType, certificate.FileName);
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("certificate")]
    [RequestSizeLimit(CertificateService.MaxBytes + 100_000)]
    public async Task<ActionResult> UploadCertificate(IFormFile file, CancellationToken ct)
    {
        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        return FromResult(await certificates.UploadAsync(file.FileName, file.ContentType, stream.ToArray(), ct));
    }

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("premises")]
    public async Task<ActionResult> Premises(CancellationToken ct) => Ok(await certificates.PremisesAsync(ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("premises")]
    public async Task<ActionResult> AddPremises(PremisesRequest request, CancellationToken ct) => FromResult(await certificates.AddPremisesAsync(request.Name, request.Address, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("premises/{id:int}/confirm-display")]
    public async Task<ActionResult> ConfirmDisplay(int id, CancellationToken ct) => FromResult(await certificates.ConfirmDisplayAsync(id, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("premises/{id:int}/close")]
    public async Task<ActionResult> ClosePremises(int id, CancellationToken ct) => FromResult(await certificates.CloseAsync(id, ct));

    private void Touch(LendingRegistration registration)
    {
        registration.UpdatedAt = DateTime.UtcNow;
        registration.UpdatedBy = user.Username;
    }

    private async Task<LendingRegistration> Load(CancellationToken ct, bool track = true)
    {
        var query = track ? db.LendingRegistrations : db.LendingRegistrations.AsNoTracking();
        var registration = await query.FirstOrDefaultAsync(r => r.Id == LendingRegistration.SingletonId, ct);
        if (registration is not null) return registration;

        registration = new LendingRegistration();
        if (track) db.LendingRegistrations.Add(registration);
        return registration;
    }

    private async Task<ActionResult<RegistrationResponse>> Present(CancellationToken ct)
    {
        var registration = await Load(ct, track: false);
        return RegistrationResponse.From(registration, await gate.EvaluateAsync(ct));
    }
}
