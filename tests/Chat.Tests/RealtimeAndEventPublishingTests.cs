using Chat.Api.Hubs;
using Chat.Contracts;
using Chat.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Chat.Tests;

public sealed class RealtimeAndEventPublishingTests
{
    [Fact]
    public async Task CreateConversation_PublishesCreatedEvent_AndBroadcastsConversationUpdatedToAll()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.CreateConversationAsync(
            new CreateConversationRequest("cust-20", "Hoa", "Loi dang nhap"));

        Assert.True(result.IsSuccess);
        var dto = result.Value!;

        // RabbitMQ event
        var pub = Assert.Single(publisher.Events);
        Assert.Equal(MessagingTopology.ConversationCreatedRoutingKey, pub.RoutingKey);
        Assert.Equal(nameof(ConversationCreatedEvent), pub.EventType);
        Assert.Equal(dto.Id, pub.ConversationId);
        var payload = Assert.IsType<ConversationCreatedEvent>(pub.Payload);
        Assert.Equal("cust-20", payload.CustomerId);
        Assert.Equal("Hoa", payload.CustomerName);
        Assert.Equal("Loi dang nhap", payload.Subject);

        // SignalR broadcast to All
        var inv = Assert.Single(hub.Invocations);
        Assert.Equal("All", inv.Target);
        Assert.Equal(ChatHubEvents.ConversationUpdated, inv.Method);
        var sentDto = Assert.IsType<ConversationDto>(Assert.Single(inv.Arguments));
        Assert.Equal(dto.Id, sentDto.Id);
    }

    [Fact]
    public async Task JoinConversation_PublishesAgentJoinedEvent_AndBroadcastsToGroupAndAll()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-21", "Khai"))).Value!;

        publisher.Clear();
        hub.Clear();

        var result = await service.JoinConversationAsync(
            created.Id,
            new JoinConversationRequest("agent-21", "Support 21"));

        Assert.True(result.IsSuccess);
        var expectedGroup = $"Group:{ChatHub.GroupName(created.Id)}";

        // RabbitMQ event
        var pub = Assert.Single(publisher.Events);
        Assert.Equal(MessagingTopology.AgentJoinedRoutingKey, pub.RoutingKey);
        Assert.Equal(nameof(AgentJoinedEvent), pub.EventType);
        Assert.Equal(created.Id, pub.ConversationId);
        var payload = Assert.IsType<AgentJoinedEvent>(pub.Payload);
        Assert.Equal("agent-21", payload.AgentId);
        Assert.Equal("Support 21", payload.AgentName);

        // SignalR: AgentJoined -> conversation group, ConversationUpdated -> All
        Assert.Equal(2, hub.Invocations.Count);
        Assert.Contains(hub.Invocations, i => i.Target == expectedGroup && i.Method == ChatHubEvents.AgentJoined);
        Assert.Contains(hub.Invocations, i => i.Target == "All" && i.Method == ChatHubEvents.ConversationUpdated);
    }

    [Fact]
    public async Task SendMessage_BroadcastsToConversationGroup_PublishesMessageSentEvent_AndDoesNotWriteMessageDirectlyToDb()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-22", "Linh"))).Value!;
        await service.JoinConversationAsync(created.Id, new JoinConversationRequest("agent-22", "Support 22"));

        publisher.Clear();
        hub.Clear();

        var result = await service.SendMessageAsync(
            created.Id,
            new SendMessageRequest("cust-22", "Linh", SenderRoles.Customer, "Don hang bi tre"));

        Assert.True(result.IsSuccess);
        var msg = result.Value!;
        var expectedGroup = $"Group:{ChatHub.GroupName(created.Id)}";

        // 1. SignalR group broadcast
        var inv = Assert.Single(hub.Invocations);
        Assert.Equal(expectedGroup, inv.Target);
        Assert.Equal(ChatHubEvents.ReceiveMessage, inv.Method);
        var broadcastMsg = Assert.IsType<MessageDto>(Assert.Single(inv.Arguments));
        Assert.Equal(msg.Id, broadcastMsg.Id);
        Assert.Equal("Don hang bi tre", broadcastMsg.Content);

        // 2. RabbitMQ event published for HistoryWorker
        var pub = Assert.Single(publisher.Events);
        Assert.Equal(MessagingTopology.MessageSentRoutingKey, pub.RoutingKey);
        Assert.Equal(nameof(MessageSentEvent), pub.EventType);
        Assert.Equal(created.Id, pub.ConversationId);
        var payload = Assert.IsType<MessageSentEvent>(pub.Payload);
        Assert.Equal(msg.Id, payload.MessageId);
        Assert.Equal("Don hang bi tre", payload.Content);

        // 3. Decoupled persistence: API must NOT write to Messages table directly
        Assert.Equal(0, await db.Messages.CountAsync());
    }

    [Fact]
    public async Task CloseConversation_PublishesClosedEvent_AndBroadcastsToGroupAndAll()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-23", "Nam"))).Value!;

        publisher.Clear();
        hub.Clear();

        var result = await service.CloseConversationAsync(created.Id, closedBy: "supervisor");

        Assert.True(result.IsSuccess);
        var expectedGroup = $"Group:{ChatHub.GroupName(created.Id)}";

        // RabbitMQ event
        var pub = Assert.Single(publisher.Events);
        Assert.Equal(MessagingTopology.ConversationClosedRoutingKey, pub.RoutingKey);
        Assert.Equal(nameof(ConversationClosedEvent), pub.EventType);
        Assert.Equal(created.Id, pub.ConversationId);
        var payload = Assert.IsType<ConversationClosedEvent>(pub.Payload);
        Assert.Equal("supervisor", payload.ClosedBy);

        // SignalR: ConversationClosed -> group, ConversationUpdated -> All
        Assert.Equal(2, hub.Invocations.Count);
        Assert.Contains(hub.Invocations, i => i.Target == expectedGroup && i.Method == ChatHubEvents.ConversationClosed);
        Assert.Contains(hub.Invocations, i => i.Target == "All" && i.Method == ChatHubEvents.ConversationUpdated);
    }

    [Fact]
    public void ChatHub_GroupName_MatchesExpectedFormat()
    {
        var id = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        Assert.Equal("conversation:12345678123412341234123456789abc", ChatHub.GroupName(id));
    }
}
