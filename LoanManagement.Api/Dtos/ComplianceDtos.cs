using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;

namespace LoanManagement.Api.Dtos;

// ---- Registration and the lending gate (1.1) ----

public record GateResponse(LendingMode Mode, bool CanOriginate, bool CanMoveMoney, bool IsTest, IReadOnlyList<string> Reasons)
{
    public static GateResponse From(LendingGateResult g) => new(g.Mode, g.CanOriginate, g.CanMoveMoney, g.IsTest, g.Reasons);
}

// What every signed-in user may see: enough to show the TEST banner and the registration number.
public record LendingStatusResponse(
    LendingMode Mode, bool IsTest, bool EmergencyStop, RegistrationStatus RegistrationStatus, string? RegistrationNumber)
{
    public static LendingStatusResponse From(LendingGateResult g, bool emergencyStop) =>
        new(g.Mode, g.IsTest, emergencyStop, g.RegistrationStatus, g.RegistrationNumber);
}

public record RegistrationResponse(
    RegistrationStatus Status, string? RegistrationNumber, DateOnly? CertificateIssueDate, string? RegisteredActivities,
    string? Conditions, bool SandboxMode, bool EmergencyStop, string? EmergencyStopReason, DateTime? EmergencyStopAt,
    bool AppliedOverride, string? AppliedOverrideLegalAdvice, string? AppliedOverrideBy, DateTime? AppliedOverrideAt,
    DateTime UpdatedAt, string? UpdatedBy, GateResponse Gate)
{
    public static RegistrationResponse From(LendingRegistration r, LendingGateResult gate) => new(
        r.Status, r.RegistrationNumber, r.CertificateIssueDate, r.RegisteredActivities, r.Conditions, r.SandboxMode,
        r.EmergencyStop, r.EmergencyStopReason, r.EmergencyStopAt, r.AppliedOverride, r.AppliedOverrideLegalAdvice,
        r.AppliedOverrideBy, r.AppliedOverrideAt, r.UpdatedAt, r.UpdatedBy, GateResponse.From(gate));
}

public class RegistrationUpdateRequest
{
    [Required] public RegistrationStatus? Status { get; set; }
    [StringLength(50)] public string? RegistrationNumber { get; set; }
    public DateOnly? CertificateIssueDate { get; set; }
    [StringLength(500)] public string? RegisteredActivities { get; set; }
    [StringLength(2000)] public string? Conditions { get; set; }
    [Required, StringLength(500)] public string Reason { get; set; } = string.Empty;
}

public class SwitchRequest
{
    [Required] public bool? Enabled { get; set; }
    [Required, StringLength(500)] public string Reason { get; set; } = string.Empty;
}

public class AppliedOverrideRequest
{
    [Required] public bool? Enabled { get; set; }

    // Required when switching the override on: the legal advice that is being relied on.
    [StringLength(2000)] public string? LegalAdvice { get; set; }
}

// ---- Regulatory parameter store (1.4) ----

public record ParameterResponse(
    int Id, string Key, string Name, string Category, ParameterValueType ValueType, string? Value, string? Unit,
    string LegalSource, VerificationStatus Verification, bool IsMandatory, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    ParameterStatus Status, string ProposedBy, DateTime ProposedAt, string? ChangeReason, string? ReviewedBy,
    DateTime? ReviewedAt, string? ReviewNote)
{
    public static ParameterResponse From(RegulatoryParameter p) => new(
        p.Id, p.Key, p.Name, p.Category, p.ValueType, p.Value, p.Unit, p.LegalSource, p.Verification, p.IsMandatory,
        p.EffectiveFrom, p.EffectiveTo, p.Status, p.ProposedBy, p.ProposedAt, p.ChangeReason, p.ReviewedBy,
        p.ReviewedAt, p.ReviewNote);
}

public class ParameterProposalRequest
{
    [Required, StringLength(100)] public string Key { get; set; } = string.Empty;
    [Required, StringLength(4000)] public string Value { get; set; } = string.Empty;
    [Required] public DateOnly? EffectiveFrom { get; set; }
    [Required] public VerificationStatus? Verification { get; set; }
    [StringLength(300)] public string? LegalSource { get; set; }
    [Required, StringLength(500)] public string ChangeReason { get; set; } = string.Empty;
}

public class ReviewRequest
{
    [StringLength(500)] public string? Note { get; set; }
}

public record ParameterOverviewResponse(DateOnly AsAt, IReadOnlyList<ParameterResponse> Parameters, IReadOnlyList<string> BlockingIssues);

// ---- Calendar, holidays and business days (1.2, 7.1) ----

public record ObligationResponse(
    int Id, string Name, string LegalSource, ObligationFrequency Frequency, string DueDateRule, DateOnly? NextDueDate,
    string? Owner, ObligationStatus Status, int ReminderDaysBefore, string? EvidenceReference, string? Notes,
    DateOnly? LastSubmittedOn, bool IsOverdue, bool ReminderDue, int? DaysUntilDue, DateTime UpdatedAt, string? UpdatedBy)
{
    public static ObligationResponse From(ComplianceObligation o, DateOnly today)
    {
        var tracked = o.Status == ObligationStatus.Open && o.NextDueDate is not null;
        int? days = tracked ? o.NextDueDate!.Value.DayNumber - today.DayNumber : null;
        return new(o.Id, o.Name, o.LegalSource, o.Frequency, o.DueDateRule, o.NextDueDate, o.Owner, o.Status,
            o.ReminderDaysBefore, o.EvidenceReference, o.Notes, o.LastSubmittedOn,
            IsOverdue: days is < 0, ReminderDue: days is >= 0 && days <= o.ReminderDaysBefore, days, o.UpdatedAt, o.UpdatedBy);
    }
}

public class ObligationRequest
{
    [Required, StringLength(200)] public string Name { get; set; } = string.Empty;
    [Required, StringLength(300)] public string LegalSource { get; set; } = string.Empty;
    [Required] public ObligationFrequency? Frequency { get; set; }
    [Required, StringLength(500)] public string DueDateRule { get; set; } = string.Empty;
    public DateOnly? NextDueDate { get; set; }
    [StringLength(100)] public string? Owner { get; set; }
    [Required] public ObligationStatus? Status { get; set; }
    [Range(0, 365)] public int ReminderDaysBefore { get; set; } = 30;
    [StringLength(500)] public string? EvidenceReference { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public DateOnly? LastSubmittedOn { get; set; }
}

public record HolidayResponse(int? Id, DateOnly Date, string Name, bool IsAdHoc);

public class HolidayRequest
{
    [Required] public DateOnly? Date { get; set; }
    [Required, StringLength(200)] public string Name { get; set; } = string.Empty;
}

public record BusinessDayResult(DateOnly From, DateOnly To, int BusinessDays);

public record BusinessDayAddResult(DateOnly From, int Days, DateOnly Result);

// ---- Users and roles (9.2) ----

public record UserResponse(
    int Id, string Username, string Role, int? CustomerId, DateTime CreatedAt,
    DateTime? AccessExpiresAt = null, string? AccessReason = null, bool AccessEnded = false);

public class CreateStaffRequest
{
    [Required, StringLength(100, MinimumLength = 3)] public string Username { get; set; } = string.Empty;
    [Required, StringLength(128, MinimumLength = 8)] public string Password { get; set; } = string.Empty;
    [Required] public UserRole? Role { get; set; }

    // Required for an Auditor. Other staff may have one too, for temporary access.
    public DateTime? AccessExpiresAt { get; set; }
    [StringLength(500)] public string? AccessReason { get; set; }
}

public class ChangeRoleRequest
{
    [Required] public UserRole? Role { get; set; }
}

public class SetAccessRequest
{
    // Leave empty to remove the limit (not allowed for an Auditor).
    public DateTime? AccessExpiresAt { get; set; }
    [Required, StringLength(500)] public string Reason { get; set; } = string.Empty;
}
