namespace LoanManagement.Api.Models;

public enum RegistrationStatus
{
    NotApplied = 1,
    Applied = 2,
    Registered = 3,
    StoppedByRegulator = 4
}

// The single row (Id = 1) that drives the global lending gate (requirement 1.1).
public class LendingRegistration
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public RegistrationStatus Status { get; set; } = RegistrationStatus.NotApplied;
    public string? RegistrationNumber { get; set; }
    public DateOnly? CertificateIssueDate { get; set; }
    public string? RegisteredActivities { get; set; }
    public string? Conditions { get; set; }

    // While true every workflow runs but money cannot move and documents are watermarked TEST.
    public bool SandboxMode { get; set; } = true;

    // Freezes new applications, approvals and disbursements; servicing keeps working.
    public bool EmergencyStop { get; set; }
    public string? EmergencyStopReason { get; set; }
    public DateTime? EmergencyStopAt { get; set; }

    // Lets the "applied" status unlock production lending; only a compliance officer may switch it on.
    public bool AppliedOverride { get; set; }
    public string? AppliedOverrideLegalAdvice { get; set; }
    public string? AppliedOverrideBy { get; set; }
    public DateTime? AppliedOverrideAt { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedBy { get; set; }
}

public enum ParameterValueType
{
    Decimal = 1,
    Integer = 2,
    Boolean = 3,
    Text = 4,
    Json = 5
}

// How far a value has been checked against the source (Appendix A of the requirements).
public enum VerificationStatus
{
    Verified = 1,
    Reported = 2,
    Confirm = 3,
    ToBeSet = 4
}

public enum ParameterStatus
{
    PendingApproval = 1,
    Approved = 2,
    Rejected = 3
}

// One version of one legal or policy value (requirement 1.4). A change creates a new PendingApproval row that a
// different user must approve (maker-checker); rows are never edited in place so history stays intact.
public class RegulatoryParameter
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public ParameterValueType ValueType { get; set; }
    public string? Value { get; set; }
    public string? Unit { get; set; }
    public string LegalSource { get; set; } = string.Empty;
    public VerificationStatus Verification { get; set; }

    // Production lending stays blocked while a mandatory parameter is empty or not yet confirmed.
    public bool IsMandatory { get; set; }

    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public ParameterStatus Status { get; set; } = ParameterStatus.PendingApproval;

    public string ProposedBy { get; set; } = string.Empty;
    public int? ProposedByUserId { get; set; }
    public DateTime ProposedAt { get; set; } = DateTime.UtcNow;
    public string? ChangeReason { get; set; }

    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

// Ad hoc public holidays (for example a day declared by the President); the standard calendar is computed.
public class PublicHoliday
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
    public string AddedBy { get; set; } = string.Empty;
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

public enum ObligationFrequency
{
    OneOff = 1,
    Monthly = 2,
    Quarterly = 3,
    Annual = 4
}

public enum ObligationStatus
{
    ToConfirm = 1,
    Open = 2,
    Submitted = 3,
    NotApplicable = 4
}

// A recurring regulatory duty with a due date and an owner (requirement 1.2).
public class ComplianceObligation
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string LegalSource { get; set; } = string.Empty;
    public ObligationFrequency Frequency { get; set; }
    public string DueDateRule { get; set; } = string.Empty;
    public DateOnly? NextDueDate { get; set; }
    public string? Owner { get; set; }
    public ObligationStatus Status { get; set; } = ObligationStatus.ToConfirm;
    public int ReminderDaysBefore { get; set; } = 30;
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public DateOnly? LastSubmittedOn { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedBy { get; set; }
}
