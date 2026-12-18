using Chat.Api.Auth;
using Chat.Api.Services;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chat.Tests.TestDoubles;

public static class TestDbFactory
{
    public static readonly JwtOptions DefaultJwtOptions = new()
    {
        Secret = "SupportChatSystem-UnitTests-SigningKey-Minimum32Bytes!",
        Issuer = "SupportChatSystem.Tests",
        Audience = "SupportChatClients.Tests",
        ExpiryMinutes = 120
    };

    public static ChatDbContext CreateDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseInMemoryDatabase(dbName ?? $"ChatTests_{Guid.NewGuid():N}")
            .Options;

        return new ChatDbContext(options);
    }

    public static (ChatService Service, ChatDbContext Db, FakeChatEventPublisher Publisher, FakeHubContext Hub) CreateChatService(
        string? dbName = null,
        IPresenceTracker? presenceTracker = null)
    {
        var db = CreateDbContext(dbName);
        var publisher = new FakeChatEventPublisher();
        var hub = new FakeHubContext();
        var service = new ChatService(db, publisher, hub, NullLogger<ChatService>.Instance, presenceTracker);
        return (service, db, publisher, hub);
    }

    public static JwtTokenService CreateJwtTokenService(JwtOptions? options = null) =>
        new(Options.Create(options ?? DefaultJwtOptions));

    public static (AuthService Service, ChatDbContext Db, PasswordHasher<UserEntity> PasswordHasher, JwtTokenService JwtService) CreateAuthService(
        string? dbName = null,
        JwtOptions? jwtOptions = null)
    {
        var db = CreateDbContext(dbName);
        var hasher = new PasswordHasher<UserEntity>();
        var jwt = CreateJwtTokenService(jwtOptions);
        var service = new AuthService(db, hasher, jwt, NullLogger<AuthService>.Instance);
        return (service, db, hasher, jwt);
    }

    public static ServiceProvider CreateServiceProvider(string dbName)
    {
        var services = new ServiceCollection();
        services.AddDbContext<ChatDbContext>(opt => opt.UseInMemoryDatabase(dbName));
        return services.BuildServiceProvider();
    }
}
