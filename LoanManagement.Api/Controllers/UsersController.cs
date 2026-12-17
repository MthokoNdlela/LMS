using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Staff accounts and their roles. Applicants create their own accounts by registering and are never edited here.
[Authorize(Roles = Roles.Administrator)]
[Route("api/users")]
public class UsersController(AppDbContext db, ICurrentUser currentUser, IRegulatoryParameters parameters) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UserResponse>>> GetAll([FromQuery] bool staffOnly = true, CancellationToken ct = default)
    {
        var query = db.Users.AsNoTracking();
        if (staffOnly) query = query.Where(u => u.Role != UserRole.Applicant);

        var users = await query.OrderBy(u => u.Username).ToListAsync(ct);
        return Ok(users.Select(Present));
    }

    [HttpPost]
    public async Task<ActionResult<UserResponse>> CreateStaff(CreateStaffRequest request, CancellationToken ct)
    {
        var role = request.Role!.Value;
        if (role == UserRole.Applicant)
            return Invalid(nameof(request.Role), "Applicants register themselves. Choose a staff role.");

        var expires = AsUtc(request.AccessExpiresAt);
        if (AuditorAccess.ValidateGrant(role, expires, DateTime.UtcNow, await MaxAuditorDaysAsync(ct)) is { } problem)
            return Invalid(nameof(request.AccessExpiresAt), problem);
        if (role == UserRole.Auditor && string.IsNullOrWhiteSpace(request.AccessReason))
            return Invalid(nameof(request.AccessReason), "Record why this person needs access.");

        var username = request.Username.Trim();
        if (await db.Users.AnyAsync(u => u.Username == username, ct)) return ConflictProblem("That username is already taken.");

        var user = new AppUser
        {
            Username = username, Role = role, AccessExpiresAt = expires, AccessReason = request.AccessReason?.Trim(),
            AccessGrantedBy = expires is null ? null : currentUser.Username
        };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, request.Password);
        db.Users.Add(user);
        db.Audit("User.Created", user, $"{username} as {role}{(expires is null ? "" : $" until {expires:yyyy-MM-dd HH:mm} UTC")}", request.AccessReason);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetAll), Present(user));
    }

    // Extends, shortens or removes the end date of an account. The reason is kept in the audit log.
    [HttpPut("{id:int}/access")]
    public async Task<ActionResult<UserResponse>> SetAccess(int id, SetAccessRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        var expires = AsUtc(request.AccessExpiresAt);
        if (AuditorAccess.ValidateGrant(user.Role, expires, DateTime.UtcNow, await MaxAuditorDaysAsync(ct)) is { } problem)
            return user.Role == UserRole.Applicant ? ConflictProblem(problem) : Invalid(nameof(request.AccessExpiresAt), problem);
        if (user.Id == currentUser.UserId) return ConflictProblem("You cannot change your own access period.");

        var before = user.AccessExpiresAt;
        user.AccessExpiresAt = expires;
        user.AccessReason = request.Reason.Trim();
        user.AccessGrantedBy = currentUser.Username;
        db.Audit("User.AccessChanged", user, $"{user.Username}: {before?.ToString("yyyy-MM-dd HH:mm") ?? "no limit"} -> {expires?.ToString("yyyy-MM-dd HH:mm") ?? "no limit"} UTC", request.Reason);
        await db.SaveChangesAsync(ct);
        return Present(user);
    }

    // Ends access straight away. The account and its history stay; it can be given a new end date later.
    [HttpPost("{id:int}/revoke-access")]
    public async Task<ActionResult<UserResponse>> RevokeAccess(int id, [FromBody] SetAccessRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();
        if (user.Role == UserRole.Applicant) return ConflictProblem("Applicant accounts do not have an access period.");
        if (user.Id == currentUser.UserId) return ConflictProblem("You cannot revoke your own access.");

        user.AccessExpiresAt = DateTime.UtcNow;
        user.AccessReason = request.Reason.Trim();
        user.AccessGrantedBy = currentUser.Username;
        db.Audit("User.AccessRevoked", user, user.Username, request.Reason);
        await db.SaveChangesAsync(ct);
        return Present(user);
    }

    [HttpPut("{id:int}/role")]
    public async Task<ActionResult<UserResponse>> ChangeRole(int id, ChangeRoleRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        var role = request.Role!.Value;
        if (user.Role == UserRole.Applicant || role == UserRole.Applicant)
            return ConflictProblem("Applicant accounts and staff accounts cannot be converted into each other.");
        if (user.Id == currentUser.UserId) return ConflictProblem("You cannot change your own role.");
        if (user.Role == role) return Present(user);

        var before = user.Role;
        user.Role = role;
        db.Audit("User.RoleChanged", user, $"{user.Username}: {before} -> {role}");
        await db.SaveChangesAsync(ct);
        return Present(user);
    }

    private async Task<int> MaxAuditorDaysAsync(CancellationToken ct) =>
        int.TryParse((await parameters.GetAsync(ParameterKeys.AuditorMaxAccessDays, DateOnly.FromDateTime(DateTime.UtcNow), ct))?.Value, out var days) && days > 0
            ? days : AuditorAccess.DefaultMaxDays;

    private static DateTime? AsUtc(DateTime? value) => value is null ? null
        : value.Value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value.Value.ToUniversalTime();

    private static UserResponse Present(AppUser u) =>
        new(u.Id, u.Username, u.Role.ToString(), u.CustomerId, u.CreatedAt, u.AccessExpiresAt, u.AccessReason, AuditorAccess.Check(u.AccessExpiresAt, DateTime.UtcNow) is not null);
}
