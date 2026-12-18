using Chat.Contracts;
using Chat.Tests.TestDoubles;
using Xunit;

namespace Chat.Tests;

public sealed class ConversationLifecycleTests
{
    [Fact]
    public async Task FullLifecycle_Waiting_To_Active_To_Closed_Succeeds()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        // 1. Create -> Waiting
        var createResult = await service.CreateConversationAsync(
            new CreateConversationRequest(" cust-01 ", " Nguyen Van A ", " Ho tro thanh toan "));

        Assert.True(createResult.IsSuccess);
        Assert.Equal(201, createResult.StatusCode);
        Assert.NotNull(createResult.Value);

        var created = createResult.Value!;
        Assert.Equal(ConversationStatuses.Waiting, created.Status);
        Assert.Equal("cust-01", created.CustomerId);
        Assert.Equal("Nguyen Van A", created.CustomerName);
        Assert.Equal("Ho tro thanh toan", created.Subject);
        Assert.Null(created.AgentId);
        Assert.Null(created.JoinedAt);
        Assert.Null(created.ClosedAt);

        // Verify filter by Waiting
        var waitingList = await service.GetConversationsAsync(ConversationStatuses.Waiting);
        Assert.Single(waitingList);
        Assert.Equal(created.Id, waitingList[0].Id);

        // 2. Join -> Active
        var joinResult = await service.JoinConversationAsync(
            created.Id,
            new JoinConversationRequest(" agent-01 ", " Tran Thi B "));

        Assert.True(joinResult.IsSuccess);
        Assert.Equal(200, joinResult.StatusCode);
        Assert.NotNull(joinResult.Value);

        var active = joinResult.Value!;
        Assert.Equal(ConversationStatuses.Active, active.Status);
        Assert.Equal("agent-01", active.AgentId);
        Assert.Equal("Tran Thi B", active.AgentName);
        Assert.NotNull(active.JoinedAt);
        Assert.Null(active.ClosedAt);

        // Verify filter by Active (case-insensitive)
        var activeList = await service.GetConversationsAsync("active");
        Assert.Single(activeList);
        Assert.Equal(created.Id, activeList[0].Id);
        Assert.Empty(await service.GetConversationsAsync(ConversationStatuses.Waiting));

        // 3. Close -> Closed
        var closeResult = await service.CloseConversationAsync(created.Id, closedBy: "agent-01");

        Assert.True(closeResult.IsSuccess);
        Assert.Equal(200, closeResult.StatusCode);
        Assert.NotNull(closeResult.Value);

        var closed = closeResult.Value!;
        Assert.Equal(ConversationStatuses.Closed, closed.Status);
        Assert.NotNull(closed.ClosedAt);
        Assert.True(closed.ClosedAt >= closed.JoinedAt);

        // Verify persisted lookup
        var fetched = await service.GetConversationByIdAsync(created.Id);
        Assert.NotNull(fetched);
        Assert.Equal(ConversationStatuses.Closed, fetched!.Status);
        Assert.Single(await service.GetConversationsAsync(ConversationStatuses.Closed));
    }

    [Fact]
    public async Task CreateConversation_WithMissingCustomerInfo_Returns400()
    {
        var (service, db, publisher, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.CreateConversationAsync(new CreateConversationRequest("", "Alice"));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("INVALID_CONVERSATION", result.Error?.Code);
        Assert.Empty(publisher.Events);
        Assert.Empty(hub.Invocations);
    }

    [Fact]
    public async Task JoinConversation_WhenAlreadyActiveOrClosed_Returns400InvalidState()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-02", "Bob"))).Value!;

        // First join succeeds
        var firstJoin = await service.JoinConversationAsync(
            created.Id,
            new JoinConversationRequest("agent-1", "Agent 1"));
        Assert.True(firstJoin.IsSuccess);

        // Second join on Active conversation fails with 400
        var secondJoin = await service.JoinConversationAsync(
            created.Id,
            new JoinConversationRequest("agent-2", "Agent 2"));
        Assert.False(secondJoin.IsSuccess);
        Assert.Equal(400, secondJoin.StatusCode);
        Assert.Equal("INVALID_STATE", secondJoin.Error?.Code);

        // Close then try to join -> fails with 400
        await service.CloseConversationAsync(created.Id, "agent-1");
        var joinAfterClose = await service.JoinConversationAsync(
            created.Id,
            new JoinConversationRequest("agent-2", "Agent 2"));
        Assert.False(joinAfterClose.IsSuccess);
        Assert.Equal(400, joinAfterClose.StatusCode);
        Assert.Equal("INVALID_STATE", joinAfterClose.Error?.Code);
    }

    [Fact]
    public async Task JoinConversation_WithMissingAgentInfo_Returns400()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-03", "Charlie"))).Value!;

        var result = await service.JoinConversationAsync(created.Id, new JoinConversationRequest(" ", ""));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("INVALID_AGENT", result.Error?.Code);
    }

    [Fact]
    public async Task JoinConversation_WhenNotFound_Returns404()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.JoinConversationAsync(
            Guid.NewGuid(),
            new JoinConversationRequest("agent-1", "Agent 1"));

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("CONVERSATION_NOT_FOUND", result.Error?.Code);
    }

    [Fact]
    public async Task CloseConversation_WhenAlreadyClosed_Returns400()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-04", "Dana"))).Value!;

        var firstClose = await service.CloseConversationAsync(created.Id, "cust-04");
        Assert.True(firstClose.IsSuccess);

        var secondClose = await service.CloseConversationAsync(created.Id, "cust-04");
        Assert.False(secondClose.IsSuccess);
        Assert.Equal(400, secondClose.StatusCode);
        Assert.Equal("ALREADY_CLOSED", secondClose.Error?.Code);
    }

    [Fact]
    public async Task CloseConversation_WhenNotFound_Returns404()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.CloseConversationAsync(Guid.NewGuid(), "admin");

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("CONVERSATION_NOT_FOUND", result.Error?.Code);
    }
}
