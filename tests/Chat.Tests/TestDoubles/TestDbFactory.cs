using Chat.Api.Services;
using Chat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chat.Tests.TestDoubles;

public static class TestDbFactory
{
    public static ChatDbContext CreateDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseInMemoryDatabase(dbName ?? $"ChatTests_{Guid.NewGuid():N}")
            .Options;

        return new ChatDbContext(options);
    }

    public static (ChatService Service, ChatDbContext Db, FakeChatEventPublisher Publisher, FakeHubContext Hub) CreateChatService(string? dbName = null)
    {
        var db = CreateDbContext(dbName);
        var publisher = new FakeChatEventPublisher();
        var hub = new FakeHubContext();
        var service = new ChatService(db, publisher, hub, NullLogger<ChatService>.Instance);
        return (service, db, publisher, hub);
    }

    public static ServiceProvider CreateServiceProvider(string dbName)
    {
        var services = new ServiceCollection();
        services.AddDbContext<ChatDbContext>(opt => opt.UseInMemoryDatabase(dbName));
        return services.BuildServiceProvider();
    }
}
