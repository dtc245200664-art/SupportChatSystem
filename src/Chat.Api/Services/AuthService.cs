using System.Security.Claims;
using Chat.Api.Auth;
using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Mapping;
using Chat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Chat.Api.Services;

public interface IAuthService
{
    Task<ServiceResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    Task<ServiceResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<ServiceResult<UserDto>> GetCurrentUserAsync(ClaimsPrincipal principal, CancellationToken ct = default);
    Task<IReadOnlyList<AgentSummaryDto>> GetAgentsAsync(CancellationToken ct = default);
    Task<ServiceResult<UserDto>> CreateAgentAsync(CreateAgentRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<UserDto>> GetAllUsersAsync(CancellationToken ct = default);
}

public sealed class AuthService(
    ChatDbContext db,
    IPasswordHasher<UserEntity> passwordHasher,
    IJwtTokenService jwtTokenService,
    ILogger<AuthService> logger) : IAuthService
{
    private const int MaxEmailLength = 256;
    private const int MaxNameLength = 200;
    private const int MaxDepartmentLength = 100;
    private const int MinPasswordLength = 6;

    public async Task<ServiceResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.FullName)
            || string.IsNullOrWhiteSpace(request.Password))
        {
            return ServiceResult<AuthResponse>.Fail(
                "INVALID_REGISTRATION",
                "Thieu email, ho ten hoac mat khau.",
                StatusCodes.Status400BadRequest);
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var fullName = request.FullName.Trim();

        if (normalizedEmail.Length > MaxEmailLength || !IsValidEmail(normalizedEmail))
        {
            return ServiceResult<AuthResponse>.Fail(
                "INVALID_EMAIL",
                "Dia chi email khong hop le.",
                StatusCodes.Status400BadRequest);
        }

        if (fullName.Length > MaxNameLength)
        {
            return ServiceResult<AuthResponse>.Fail(
                "INVALID_NAME",
                $"Ho ten khong duoc vuot qua {MaxNameLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        if (request.Password.Length < MinPasswordLength)
        {
            return ServiceResult<AuthResponse>.Fail(
                "WEAK_PASSWORD",
                $"Mat khau phai co it nhat {MinPasswordLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        var emailExists = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (emailExists)
        {
            return ServiceResult<AuthResponse>.Fail(
                "EMAIL_EXISTS",
                "Email nay da duoc dang ky.",
                StatusCodes.Status409Conflict);
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new UserEntity
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            FullName = fullName,
            Role = UserRoles.Customer,
            Department = null,
            CreatedAt = now,
            LastLoginAt = now
        };
        entity.PasswordHash = passwordHasher.HashPassword(entity, request.Password);

        db.Users.Add(entity);
        await db.SaveChangesAsync(ct);

        var (token, expiresAt) = jwtTokenService.CreateToken(entity);
        logger.LogInformation("Registered new customer account {Email} ({UserId}).", entity.Email, entity.Id);

        return ServiceResult<AuthResponse>.Ok(
            new AuthResponse(token, expiresAt, entity.ToDto()),
            StatusCodes.Status201Created);
    }

    public async Task<ServiceResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return ServiceResult<AuthResponse>.Fail(
                "INVALID_CREDENTIALS",
                "Email hoac mat khau khong dung.",
                StatusCodes.Status401Unauthorized);
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);
        if (user is null)
        {
            return ServiceResult<AuthResponse>.Fail(
                "INVALID_CREDENTIALS",
                "Email hoac mat khau khong dung.",
                StatusCodes.Status401Unauthorized);
        }

        var verifyResult = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verifyResult == PasswordVerificationResult.Failed)
        {
            return ServiceResult<AuthResponse>.Fail(
                "INVALID_CREDENTIALS",
                "Email hoac mat khau khong dung.",
                StatusCodes.Status401Unauthorized);
        }

        if (verifyResult == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        }

        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var (token, expiresAt) = jwtTokenService.CreateToken(user);
        logger.LogInformation("User {Email} ({Role}) logged in.", user.Email, user.Role);

        return ServiceResult<AuthResponse>.Ok(new AuthResponse(token, expiresAt, user.ToDto()));
    }

    public async Task<ServiceResult<UserDto>> GetCurrentUserAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var userIdClaim = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");

        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return ServiceResult<UserDto>.Fail(
                "UNAUTHORIZED",
                "Token khong hop le.",
                StatusCodes.Status401Unauthorized);
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return ServiceResult<UserDto>.Fail(
                "USER_NOT_FOUND",
                "Khong tim thay tai khoan.",
                StatusCodes.Status401Unauthorized);
        }

        return ServiceResult<UserDto>.Ok(user.ToDto());
    }

    public async Task<IReadOnlyList<AgentSummaryDto>> GetAgentsAsync(CancellationToken ct = default)
    {
        var agents = await db.Users.AsNoTracking()
            .Where(u => u.Role == UserRoles.Agent || u.Role == UserRoles.Admin)
            .OrderBy(u => u.Role)
            .ThenBy(u => u.FullName)
            .ToListAsync(ct);

        var activeConversations = await db.Conversations.AsNoTracking()
            .Where(c => c.Status == ConversationStatuses.Active && c.AgentId != null)
            .Select(c => c.AgentId!)
            .ToListAsync(ct);

        return agents.Select(agent =>
        {
            var idStr = agent.Id.ToString();
            var activeCount = activeConversations.Count(aid =>
                string.Equals(aid, idStr, StringComparison.OrdinalIgnoreCase)
                || string.Equals(aid, agent.Email, StringComparison.OrdinalIgnoreCase));

            return new AgentSummaryDto(
                Id: agent.Id,
                Email: agent.Email,
                FullName: agent.FullName,
                Role: agent.Role,
                Department: agent.Department,
                ActiveConversationCount: activeCount,
                LastLoginAt: agent.LastLoginAt);
        }).ToList();
    }

    public async Task<ServiceResult<UserDto>> CreateAgentAsync(CreateAgentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.FullName)
            || string.IsNullOrWhiteSpace(request.Password))
        {
            return ServiceResult<UserDto>.Fail(
                "INVALID_AGENT_REQUEST",
                "Thieu email, ho ten hoac mat khau.",
                StatusCodes.Status400BadRequest);
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var fullName = request.FullName.Trim();
        var department = string.IsNullOrWhiteSpace(request.Department) ? null : request.Department.Trim();

        if (normalizedEmail.Length > MaxEmailLength || !IsValidEmail(normalizedEmail))
        {
            return ServiceResult<UserDto>.Fail(
                "INVALID_EMAIL",
                "Dia chi email khong hop le.",
                StatusCodes.Status400BadRequest);
        }

        if (fullName.Length > MaxNameLength)
        {
            return ServiceResult<UserDto>.Fail(
                "INVALID_NAME",
                $"Ho ten khong duoc vuot qua {MaxNameLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        if (department?.Length > MaxDepartmentLength)
        {
            return ServiceResult<UserDto>.Fail(
                "INVALID_DEPARTMENT",
                $"Phong ban khong duoc vuot qua {MaxDepartmentLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        if (request.Password.Length < MinPasswordLength)
        {
            return ServiceResult<UserDto>.Fail(
                "WEAK_PASSWORD",
                $"Mat khau phai co it nhat {MinPasswordLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        var emailExists = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (emailExists)
        {
            return ServiceResult<UserDto>.Fail(
                "EMAIL_EXISTS",
                "Email nay da ton tai trong he thong.",
                StatusCodes.Status409Conflict);
        }

        var entity = new UserEntity
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            FullName = fullName,
            Role = UserRoles.Agent,
            Department = department,
            CreatedAt = DateTimeOffset.UtcNow
        };
        entity.PasswordHash = passwordHasher.HashPassword(entity, request.Password);

        db.Users.Add(entity);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Admin created new agent account {Email} ({UserId}).", entity.Email, entity.Id);
        return ServiceResult<UserDto>.Ok(entity.ToDto(), StatusCodes.Status201Created);
    }

    public async Task<IReadOnlyList<UserDto>> GetAllUsersAsync(CancellationToken ct = default)
    {
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.Role)
            .ThenByDescending(u => u.CreatedAt)
            .ToListAsync(ct);

        return users.Select(u => u.ToDto()).ToList();
    }

    private static bool IsValidEmail(string email)
    {
        var atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex != email.LastIndexOf('@'))
        {
            return false;
        }

        var domain = email[(atIndex + 1)..];
        return domain.Length >= 3 && domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }
}
