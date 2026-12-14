using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Staff accounts and their roles. Applicants create their own accounts by registering and are never edited here.
[Authorize(Roles = Roles.Administrator)]
[Route("api/users")]
public class UsersController(AppDbContext db, ICurrentUser currentUser) : ApiControllerBase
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

        var username = request.Username.Trim();
        if (await db.Users.AnyAsync(u => u.Username == username, ct)) return ConflictProblem("That username is already taken.");

        var user = new AppUser { Username = username, Role = role };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, request.Password);
        db.Users.Add(user);
        db.Audit("User.Created", user, $"{username} as {role}");
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetAll), Present(user));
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

    private static UserResponse Present(AppUser u) => new(u.Id, u.Username, u.Role.ToString(), u.CustomerId, u.CreatedAt);
}
