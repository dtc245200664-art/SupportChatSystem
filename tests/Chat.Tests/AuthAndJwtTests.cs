using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Chat.Api.Auth;
using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Tests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Chat.Tests;

public sealed class AuthAndJwtTests
{
    [Fact]
    public async Task Register_ValidRequest_Returns201_HashesPassword_AndReturnsValidJwt()
    {
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.RegisterAsync(
            new RegisterRequest("  NewUser@Example.COM ", "  Nguyen Minh  ", "StrongPass@123"));

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.NotNull(result.Value);

        var response = result.Value!;
        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        Assert.True(response.ExpiresAt > DateTimeOffset.UtcNow);
        Assert.Equal("newuser@example.com", response.User.Email);
        Assert.Equal("Nguyen Minh", response.User.FullName);
        Assert.Equal(UserRoles.Customer, response.User.Role);
        Assert.Null(response.User.Department);
        Assert.NotNull(response.User.LastLoginAt);

        // Verify password is stored hashed in DB and not plaintext
        var persisted = await db.Users.AsNoTracking().SingleAsync(u => u.Id == response.User.Id);
        Assert.NotEqual("StrongPass@123", persisted.PasswordHash);
        var verify = hasher.VerifyHashedPassword(persisted, persisted.PasswordHash, "StrongPass@123");
        Assert.NotEqual(PasswordVerificationResult.Failed, verify);

        // Verify returned JWT is readable and matches user
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
        Assert.Equal(persisted.Id.ToString(), jwt.Claims.First(c => c.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Equal("newuser@example.com", jwt.Claims.First(c => c.Type == JwtRegisteredClaimNames.Email).Value);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns409Conflict()
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var first = await authService.RegisterAsync(
            new RegisterRequest("dup@example.com", "First User", "Password123"));
        Assert.True(first.IsSuccess);
        Assert.Equal(201, first.StatusCode);

        var duplicate = await authService.RegisterAsync(
            new RegisterRequest("DUP@EXAMPLE.COM", "Second User", "Password456"));

        Assert.False(duplicate.IsSuccess);
        Assert.Equal(409, duplicate.StatusCode);
        Assert.Equal("EMAIL_EXISTS", duplicate.Error?.Code);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("abc")]
    [InlineData("a")]
    public async Task Register_WeakPassword_Returns400(string weakPassword)
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.RegisterAsync(
            new RegisterRequest("weak@example.com", "Weak Pass User", weakPassword));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("WEAK_PASSWORD", result.Error?.Code);
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Theory]
    [InlineData("", "Name", "Password123", "INVALID_REGISTRATION")]
    [InlineData("user@example.com", "   ", "Password123", "INVALID_REGISTRATION")]
    [InlineData("user@example.com", "Name", "", "INVALID_REGISTRATION")]
    [InlineData("not-an-email", "Name", "Password123", "INVALID_EMAIL")]
    [InlineData("bad@nodot", "Name", "Password123", "INVALID_EMAIL")]
    public async Task Register_InvalidInput_Returns400(string email, string fullName, string password, string expectedCode)
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.RegisterAsync(new RegisterRequest(email, fullName, password));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal(expectedCode, result.Error?.Code);
    }

    [Fact]
    public async Task Login_ValidCredentials_Returns200WithValidJwt_AndUpdatesLastLoginAt()
    {
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        await DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);

        var beforeLogin = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "admin@support.vn");
        Assert.Null(beforeLogin.LastLoginAt);

        var loginResult = await authService.LoginAsync(new LoginRequest("  ADMIN@SUPPORT.VN ", "Admin@123"));

        Assert.True(loginResult.IsSuccess);
        Assert.Equal(200, loginResult.StatusCode);
        Assert.NotNull(loginResult.Value);

        var auth = loginResult.Value!;
        Assert.Equal("admin@support.vn", auth.User.Email);
        Assert.Equal(UserRoles.Admin, auth.User.Role);
        Assert.Equal("Operations", auth.User.Department);
        Assert.NotNull(auth.User.LastLoginAt);

        // Validate JWT signature and claims
        var handler = new JwtSecurityTokenHandler();
        var principal = handler.ValidateToken(
            auth.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = TestDbFactory.DefaultJwtOptions.Issuer,
                ValidateAudience = true,
                ValidAudience = TestDbFactory.DefaultJwtOptions.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestDbFactory.DefaultJwtOptions.Secret)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1)
            },
            out var validatedToken);

        Assert.NotNull(validatedToken);

        Assert.Equal(auth.User.Id.ToString(), principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal(UserRoles.Admin, principal.FindFirstValue(ClaimTypes.Role));

        var afterLogin = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "admin@support.vn");
        Assert.NotNull(afterLogin.LastLoginAt);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401Unauthorized()
    {
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        await DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);

        var result = await authService.LoginAsync(new LoginRequest("lan.agent@support.vn", "WrongPassword!"));

        Assert.False(result.IsSuccess);
        Assert.Equal(401, result.StatusCode);
        Assert.Equal("INVALID_CREDENTIALS", result.Error?.Code);
    }

    [Fact]
    public async Task Login_UnknownEmail_Returns401Unauthorized()
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.LoginAsync(new LoginRequest("ghost@support.vn", "AnyPass@123"));

        Assert.False(result.IsSuccess);
        Assert.Equal(401, result.StatusCode);
        Assert.Equal("INVALID_CREDENTIALS", result.Error?.Code);
    }

    [Fact]
    public async Task GetCurrentUser_ValidAndInvalidPrincipal_ReturnsExpectedResult()
    {
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        await DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);
        var customer = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "khachhang@gmail.com");

        var validPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, customer.Id.ToString())
        ], "Bearer"));

        var okResult = await authService.GetCurrentUserAsync(validPrincipal);
        Assert.True(okResult.IsSuccess);
        Assert.Equal(200, okResult.StatusCode);
        Assert.Equal(customer.Email, okResult.Value!.Email);

        var emptyPrincipal = new ClaimsPrincipal(new ClaimsIdentity());
        var unauthResult = await authService.GetCurrentUserAsync(emptyPrincipal);
        Assert.False(unauthResult.IsSuccess);
        Assert.Equal(401, unauthResult.StatusCode);
        Assert.Equal("UNAUTHORIZED", unauthResult.Error?.Code);
    }

    [Fact]
    public async Task GetAgents_ReturnsAgentsAndAdminsWithActiveConversationCounts()
    {
        var dbName = $"AuthAgents_{Guid.NewGuid():N}";
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService(dbName);
        await using var _ = db;

        await DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);
        var lan = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "lan.agent@support.vn");

        db.Conversations.AddRange(
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c1",
                CustomerName = "Cust 1",
                AgentId = lan.Id.ToString(),
                AgentName = lan.FullName,
                Status = ConversationStatuses.Active,
                CreatedAt = DateTimeOffset.UtcNow
            },
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c2",
                CustomerName = "Cust 2",
                AgentId = lan.Email,
                AgentName = lan.FullName,
                Status = ConversationStatuses.Active,
                CreatedAt = DateTimeOffset.UtcNow
            },
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c3",
                CustomerName = "Cust 3",
                AgentId = lan.Id.ToString(),
                AgentName = lan.FullName,
                Status = ConversationStatuses.Closed,
                CreatedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();

        var agents = await authService.GetAgentsAsync();

        // 1 Admin + 2 Agents (Customer excluded)
        Assert.Equal(3, agents.Count);
        Assert.DoesNotContain(agents, a => a.Role == UserRoles.Customer);

        var lanSummary = Assert.Single(agents, a => a.Email == "lan.agent@support.vn");
        Assert.Equal(2, lanSummary.ActiveConversationCount);
    }

    [Fact]
    public async Task DatabaseSeeder_SeedsFourAccountsIdempotently()
    {
        await using var db = TestDbFactory.CreateDbContext();
        var hasher = new PasswordHasher<UserEntity>();

        await DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);
        await DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);

        var users = await db.Users.AsNoTracking().ToListAsync();
        Assert.Equal(4, users.Count);
        Assert.Contains(users, u => u.Email == "admin@support.vn" && u.Role == UserRoles.Admin);
        Assert.Contains(users, u => u.Email == "lan.agent@support.vn" && u.Role == UserRoles.Agent);
        Assert.Contains(users, u => u.Email == "minh.agent@support.vn" && u.Role == UserRoles.Agent);
        Assert.Contains(users, u => u.Email == "khachhang@gmail.com" && u.Role == UserRoles.Customer);
    }

    [Fact]
    public void JwtTokenService_CreateToken_EmitsExpectedSubEmailNameRoleAndDepartmentClaims()
    {
        var jwtService = TestDbFactory.CreateJwtTokenService();
        var userId = Guid.NewGuid();
        var user = new UserEntity
        {
            Id = userId,
            Email = "lan.agent@support.vn",
            FullName = "Tu van vien Lan",
            Role = UserRoles.Agent,
            Department = "Orders & Billing",
            PasswordHash = "hashed",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var before = DateTimeOffset.UtcNow;
        var (tokenString, expiresAt) = jwtService.CreateToken(user);

        Assert.False(string.IsNullOrWhiteSpace(tokenString));
        Assert.InRange(expiresAt, before.AddMinutes(119), DateTimeOffset.UtcNow.AddMinutes(121));

        var handler = new JwtSecurityTokenHandler();
        var jwt = handler.ReadJwtToken(tokenString);

        Assert.Equal(TestDbFactory.DefaultJwtOptions.Issuer, jwt.Issuer);
        Assert.Contains(TestDbFactory.DefaultJwtOptions.Audience, jwt.Audiences);
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Header.Alg);

        // Verify required claims: sub, email, name, role, department
        Assert.Equal(userId.ToString(), jwt.Claims.First(c => c.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Equal("lan.agent@support.vn", jwt.Claims.First(c => c.Type == JwtRegisteredClaimNames.Email).Value);
        Assert.Equal("Tu van vien Lan", jwt.Claims.First(c => c.Type == ClaimTypes.Name).Value);
        Assert.Equal(UserRoles.Agent, jwt.Claims.First(c => c.Type == ClaimTypes.Role).Value);
        Assert.Equal("Orders & Billing", jwt.Claims.First(c => c.Type == "department").Value);

        // Verify cryptographic signature validation
        var validationParams = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = TestDbFactory.DefaultJwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = TestDbFactory.DefaultJwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestDbFactory.DefaultJwtOptions.Secret)),
            ValidateLifetime = true
        };

        var principal = handler.ValidateToken(tokenString, validationParams, out var validatedToken);
        Assert.NotNull(validatedToken);
        Assert.Equal(userId.ToString(), principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal("lan.agent@support.vn", principal.FindFirstValue(ClaimTypes.Email));
        Assert.Equal("Tu van vien Lan", principal.FindFirstValue(ClaimTypes.Name));
        Assert.Equal(UserRoles.Agent, principal.FindFirstValue(ClaimTypes.Role));
    }

    [Fact]
    public void JwtTokenService_CreateToken_OmitsDepartmentClaim_WhenNullOrWhitespace()
    {
        var jwtService = TestDbFactory.CreateJwtTokenService();
        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Email = "khachhang@gmail.com",
            FullName = "Nguyen Van A",
            Role = UserRoles.Customer,
            Department = null,
            PasswordHash = "hashed",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var (tokenString, _) = jwtService.CreateToken(user);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokenString);

        Assert.DoesNotContain(jwt.Claims, c => c.Type == "department");
    }
}
