namespace LoanManagement.Api.Models;

// Values are stored as text. None is 0 on purpose: EF treats the CLR default (0) as "not set" when a column
// has a default, which would silently turn every new Applicant into an Administrator.
public enum UserRole
{
    Administrator = 1,
    Applicant = 2,
    ComplianceOfficer = 3,
    CreditOfficer = 4,
    CollectionsAgent = 5,
    Finance = 6,
    Auditor = 7
}

public static class Roles
{
    public const string Administrator = nameof(UserRole.Administrator);
    public const string Applicant = nameof(UserRole.Applicant);
    public const string ComplianceOfficer = nameof(UserRole.ComplianceOfficer);
    public const string CreditOfficer = nameof(UserRole.CreditOfficer);
    public const string CollectionsAgent = nameof(UserRole.CollectionsAgent);
    public const string Finance = nameof(UserRole.Finance);
    public const string Auditor = nameof(UserRole.Auditor);

    // Role groups for [Authorize(Roles = ...)]. Administrator belongs to every operational group.
    public const string Staff = $"{Administrator},{ComplianceOfficer},{CreditOfficer},{CollectionsAgent},{Finance},{Auditor}";
    public const string Credit = $"{Administrator},{CreditOfficer}";
    public const string Collections = $"{Administrator},{CollectionsAgent}";
    public const string FinanceTeam = $"{Administrator},{Finance}";
    public const string Servicing = $"{Administrator},{CollectionsAgent},{Finance}";
    public const string Compliance = $"{Administrator},{ComplianceOfficer}";
    public const string Oversight = $"{Administrator},{ComplianceOfficer},{Auditor}";
}

public class AppUser
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Applicant;

    // Set for Applicants once they create their own customer profile; staff have none.
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Consumer accounts: the contact details used for one-time PINs, and whether each has been proved.
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public DateTime? EmailVerifiedAt { get; set; }
    public DateTime? PhoneVerifiedAt { get; set; }

    // Sign-in protection: too many wrong passwords lock the account for a while.
    public int FailedSignIns { get; set; }
    public DateTime? LockedUntil { get; set; }

    // Time-limited accounts (every Auditor has one). After this moment the account cannot sign in and any token stops working.
    public DateTime? AccessExpiresAt { get; set; }
    public string? AccessReason { get; set; }
    public string? AccessGrantedBy { get; set; }
}
