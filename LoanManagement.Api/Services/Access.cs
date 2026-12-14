using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// Answers "who is asking and what may they see". Kept separate from ICurrentUser because the DbContext
// depends on ICurrentUser (for audit entries), so ICurrentUser itself cannot query the database.
public interface IAccess
{
    // True for every back-office role (anything except Applicant).
    bool IsStaff { get; }
    bool IsInRole(string role);

    // False for Finance, Collections and Auditor, who see identity numbers masked.
    bool SeesFullIdentity { get; }
    int? UserId { get; }
    Task<int?> CustomerIdAsync(CancellationToken ct);

    // Staff can reach any customer; an Applicant only their own profile.
    Task<bool> CanAccessCustomerAsync(int customerId, CancellationToken ct);
}

public class Access(IHttpContextAccessor accessor, AppDbContext db, ICurrentUser user) : IAccess
{
    private int? _customerId;
    private bool _customerIdLoaded;

    public bool IsStaff =>
        accessor.HttpContext?.User is { Identity.IsAuthenticated: true } principal && !principal.IsInRole(Roles.Applicant);

    public bool IsInRole(string role) => accessor.HttpContext?.User.IsInRole(role) == true;

    public bool SeesFullIdentity =>
        !IsStaff || IsInRole(Roles.Administrator) || IsInRole(Roles.ComplianceOfficer) || IsInRole(Roles.CreditOfficer);

    public int? UserId => user.UserId;

    public async Task<int?> CustomerIdAsync(CancellationToken ct)
    {
        if (_customerIdLoaded) return _customerId;

        var userId = user.UserId;
        _customerId = userId is null
            ? null
            : await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.CustomerId).FirstOrDefaultAsync(ct);
        _customerIdLoaded = true;
        return _customerId;
    }

    public async Task<bool> CanAccessCustomerAsync(int customerId, CancellationToken ct) =>
        IsStaff || await CustomerIdAsync(ct) == customerId;
}
