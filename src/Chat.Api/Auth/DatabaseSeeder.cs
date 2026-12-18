using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Chat.Api.Auth;

public static class DatabaseSeeder
{
    public static async Task SeedDefaultUsersAsync(
        ChatDbContext db,
        IPasswordHasher<UserEntity> passwordHasher,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(ct))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var seedAccounts = new (string Email, string FullName, string Password, string Role, string? Department)[]
        {
            ("admin@support.vn", "Admin Support", "Admin@123", UserRoles.Admin, "Operations"),
            ("lan.agent@support.vn", "Tu van vien Lan", "Agent@123", UserRoles.Agent, "Orders & Billing"),
            ("minh.agent@support.vn", "Tu van vien Minh", "Agent@123", UserRoles.Agent, "Technical Support"),
            ("khachhang@gmail.com", "Nguyen Van A", "Customer@123", UserRoles.Customer, null)
        };

        foreach (var account in seedAccounts)
        {
            var entity = new UserEntity
            {
                Id = Guid.NewGuid(),
                Email = account.Email,
                FullName = account.FullName,
                Role = account.Role,
                Department = account.Department,
                CreatedAt = now
            };
            entity.PasswordHash = passwordHasher.HashPassword(entity, account.Password);
            db.Users.Add(entity);
        }

        await db.SaveChangesAsync(ct);
        logger?.LogInformation("Seeded {Count} default user accounts.", seedAccounts.Length);
    }
}
