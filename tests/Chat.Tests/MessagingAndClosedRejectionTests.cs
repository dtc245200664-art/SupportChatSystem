using Chat.Contracts;
using Chat.Tests.TestDoubles;
using Xunit;

namespace Chat.Tests;

public sealed class MessagingAndClosedRejectionTests
{
    [Fact]
    public async Task SendMessage_OnClosedConversation_Returns400_AndEmitsNoSignalROrRabbitMq()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-10", "Khach Hang"))).Value!;

        await service.JoinConversationAsync(created.Id, new JoinConversationRequest("agent-10", "Tu Van Vien"));
        await service.CloseConversationAsync(created.Id, "agent-10");

        publisher.Clear();
        hub.Clear();

        var sendResult = await service.SendMessageAsync(
            created.Id,
            new SendMessageRequest("cust-10", "Khach Hang", SenderRoles.Customer, "Con ho tro khong?"));

        Assert.False(sendResult.IsSuccess);
        Assert.Equal(400, sendResult.StatusCode);
        Assert.Equal("CONVERSATION_CLOSED", sendResult.Error?.Code);
        Assert.Empty(publisher.Events);
        Assert.Empty(hub.Invocations);
    }

    [Fact]
    public async Task SendMessage_OnWaitingAndActiveConversation_Returns201_AndNormalizesFields()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-11", "Minh"))).Value!;

        // Send while Waiting with unknown role -> defaults to Customer, empty SenderName -> falls back to SenderId
        var waitingMsg = await service.SendMessageAsync(
            created.Id,
            new SendMessageRequest(" cust-11 ", "  ", "unknown-role", " Xin chao shop "));

        Assert.True(waitingMsg.IsSuccess);
        Assert.Equal(201, waitingMsg.StatusCode);
        Assert.Equal("cust-11", waitingMsg.Value!.SenderId);
        Assert.Equal("cust-11", waitingMsg.Value.SenderName);
        Assert.Equal(SenderRoles.Customer, waitingMsg.Value.SenderRole);
        Assert.Equal("Xin chao shop", waitingMsg.Value.Content);

        // Join -> Active, then send as agent (lowercase role)
        await service.JoinConversationAsync(created.Id, new JoinConversationRequest("agent-11", "Lan"));

        var activeMsg = await service.SendMessageAsync(
            created.Id,
            new SendMessageRequest("agent-11", "Lan", "agent", "Chao ban, minh giup gi duoc?"));

        Assert.True(activeMsg.IsSuccess);
        Assert.Equal(201, activeMsg.StatusCode);
        Assert.Equal(SenderRoles.Agent, activeMsg.Value!.SenderRole);
    }

    [Fact]
    public async Task SendMessage_WithMissingContentOrSender_Returns400()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-12", "An"))).Value!;

        publisher.Clear();
        hub.Clear();

        var emptyContent = await service.SendMessageAsync(
            created.Id,
            new SendMessageRequest("cust-12", "An", SenderRoles.Customer, "   "));

        Assert.False(emptyContent.IsSuccess);
        Assert.Equal(400, emptyContent.StatusCode);
        Assert.Equal("INVALID_MESSAGE", emptyContent.Error?.Code);
        Assert.Empty(publisher.Events);
        Assert.Empty(hub.Invocations);
    }

    [Fact]
    public async Task SendMessage_OnUnknownConversation_Returns404()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.SendMessageAsync(
            Guid.NewGuid(),
            new SendMessageRequest("cust-99", "Ghost", SenderRoles.Customer, "Hello"));

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("CONVERSATION_NOT_FOUND", result.Error?.Code);
        Assert.Empty(publisher.Events);
        Assert.Empty(hub.Invocations);
    }

    [Fact]
    public async Task GetMessages_WhenConversationNotFound_Returns404()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.GetMessagesAsync(Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("CONVERSATION_NOT_FOUND", result.Error?.Code);
    }
}
