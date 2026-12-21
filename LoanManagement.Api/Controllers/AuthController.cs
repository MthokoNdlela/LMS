using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
public class AuthController(AppDbContext db, TokenService tokens) : ControllerBase
{
    private readonly PasswordHasher<AppUser> _hasher = new();

    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim();
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "Username is already taken.");

        var user = new AppUser { Username = username, Role = UserRole.Applicant };
        user.PasswordHash = _hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        var (token, expires) = tokens.CreateToken(user);
        return StatusCode(StatusCodes.Status201Created, new AuthResponse(token, expires, user.Username, user.Role.ToString()));
    }

    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username, ct);

        // A locked account refuses even the right password until the time is up.
        if (user is not null && SignInLockout.IsLocked(user.LockedUntil, DateTime.UtcNow))
            return Problem(statusCode: StatusCodes.Status429TooManyRequests,
                detail: $"Too many wrong passwords. Try again in {SignInLockout.MinutesLeft(user.LockedUntil, DateTime.UtcNow)} minute(s), or reset your password.");

        var valid = user is not null &&
            _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) != PasswordVerificationResult.Failed;
        if (!valid)
        {
            if (user is not null)
            {
                var (failures, lockedUntil) = SignInLockout.OnFailure(user.FailedSignIns, DateTime.UtcNow);
                user.FailedSignIns = failures;
                user.LockedUntil = lockedUntil;
                if (lockedUntil is not null) db.Audit("Auth.AccountLocked", user, $"{user.Username} locked until {lockedUntil:HH:mm} UTC after wrong passwords");
                await db.SaveChangesAsync(ct);
            }
            return Unauthorized(new ProblemDetails { Status = 401, Detail = "Invalid username or password." });
        }
        if (user!.FailedSignIns != 0 || user.LockedUntil is not null)
        {
            user.FailedSignIns = 0;
            user.LockedUntil = null;
            await db.SaveChangesAsync(ct);
        }
        if (AuditorAccess.Check(user!.AccessExpiresAt, DateTime.UtcNow) is { } ended)
        {
            if (user.Role == UserRole.Auditor)
            {
                db.Audit("Auditor.SignInRefused", user, $"{user.Username}: {ended}");
                await db.SaveChangesAsync(ct);
            }
            return Unauthorized(new ProblemDetails { Status = 401, Detail = ended });
        }

        if (user.Role == UserRole.Auditor)
        {
            db.Audit("Auditor.SignedIn", user, $"{user.Username}; access ends {user.AccessExpiresAt:yyyy-MM-dd HH:mm} UTC");
            await db.SaveChangesAsync(ct);
        }

        var (token, expires) = tokens.CreateToken(user!);
        user.LastSignInAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return new AuthResponse(token, expires, user!.Username, user.Role.ToString());
    }
}
