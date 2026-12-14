using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public static class AdminSeeder
{
    public static async Task EnsureAdminAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        var username = config["Admin:Username"]?.Trim();
        var password = config["Admin:Password"];
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)) return;

        if (username.Length < 3 || password.Length < 8)
            throw new InvalidOperationException("Admin:Username needs at least 3 characters and Admin:Password at least 8.");

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username);

        if (user is null)
        {
            user = new AppUser { Username = username, Role = UserRole.Administrator };
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            logger.LogInformation("Created the admin account '{Username}'.", username);
        }
        else if (user.Role != UserRole.Administrator)
        {
            // The existing password is left alone; only the role is restored.
            user.Role = UserRole.Administrator;
            await db.SaveChangesAsync();
            logger.LogInformation("Promoted '{Username}' to Administrator.", username);
        }
    }
}
