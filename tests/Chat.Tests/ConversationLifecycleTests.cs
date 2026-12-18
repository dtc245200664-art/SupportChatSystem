using Chat.Contracts;
using Chat.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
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
        Assert.Equal(TicketCategories.General, created.Category);
        Assert.Equal(TicketPriorities.Normal, created.Priority);
        Assert.Null(created.Rating);
        Assert.Null(created.RatingComment);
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

    [Fact]
    public async Task Validation_ExceedingMaxLengths_Returns400()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var longId = new string('x', 101);
        var longSubject = new string('s', 301);
        var longContent = new string('m', 4001);

        var badCreateId = await service.CreateConversationAsync(new CreateConversationRequest(longId, "Alice"));
        Assert.False(badCreateId.IsSuccess);
        Assert.Equal(400, badCreateId.StatusCode);
        Assert.Equal("INVALID_CONVERSATION", badCreateId.Error?.Code);

        var badCreateSubject = await service.CreateConversationAsync(new CreateConversationRequest("cust-1", "Alice", longSubject));
        Assert.False(badCreateSubject.IsSuccess);
        Assert.Equal(400, badCreateSubject.StatusCode);

        var created = (await service.CreateConversationAsync(new CreateConversationRequest("cust-1", "Alice"))).Value!;

        var badJoin = await service.JoinConversationAsync(created.Id, new JoinConversationRequest(longId, "Agent"));
        Assert.False(badJoin.IsSuccess);
        Assert.Equal(400, badJoin.StatusCode);
        Assert.Equal("INVALID_AGENT", badJoin.Error?.Code);

        var badMsg = await service.SendMessageAsync(created.Id, new SendMessageRequest("cust-1", "Alice", SenderRoles.Customer, longContent));
        Assert.False(badMsg.IsSuccess);
        Assert.Equal(400, badMsg.StatusCode);
        Assert.Equal("INVALID_MESSAGE", badMsg.Error?.Code);
    }

    [Fact]
    public async Task JoinConversation_ConcurrentAgents_OnlyOneSucceeds()
    {
        var dbName = $"ConcurrentJoin_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var publisher = new FakeChatEventPublisher();
        var hub = new FakeHubContext();

        Guid convId;
        using (var createScope = sp.CreateScope())
        {
            var svc = new Chat.Api.Services.ChatService(
                createScope.ServiceProvider.GetRequiredService<Chat.Infrastructure.Persistence.ChatDbContext>(),
                publisher,
                hub,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Chat.Api.Services.ChatService>.Instance);
            convId = (await svc.CreateConversationAsync(new CreateConversationRequest("cust-race", "Race Customer"))).Value!.Id;
        }

        async Task<Chat.Api.Services.ServiceResult<ConversationDto>> TryJoinAsync(string agentId)
        {
            using var scope = sp.CreateScope();
            var svc = new Chat.Api.Services.ChatService(
                scope.ServiceProvider.GetRequiredService<Chat.Infrastructure.Persistence.ChatDbContext>(),
                publisher,
                hub,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Chat.Api.Services.ChatService>.Instance);
            return await svc.JoinConversationAsync(convId, new JoinConversationRequest(agentId, $"Name {agentId}"));
        }

        var results = await Task.WhenAll(TryJoinAsync("agent-A"), TryJoinAsync("agent-B"), TryJoinAsync("agent-C"));

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(2, results.Count(r => !r.IsSuccess && r.StatusCode == 400 && r.Error?.Code == "INVALID_STATE"));
    }

    [Fact]
    public async Task CreateConversation_WithCategoryAndPriority_PersistsAndNormalizesFields()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.CreateConversationAsync(
            new CreateConversationRequest(
                CustomerId: "cust-ent-1",
                CustomerName: "Le Thi C",
                Subject: "Loi thanh toan the",
                Category: "  Orders & Billing  ",
                Priority: "urgent"));

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);

        var dto = result.Value!;
        Assert.Equal(TicketCategories.OrdersAndBilling, dto.Category);
        Assert.Equal(TicketPriorities.Urgent, dto.Priority);
        Assert.Null(dto.Rating);
        Assert.Null(dto.RatingComment);

        var fetched = await service.GetConversationByIdAsync(dto.Id);
        Assert.NotNull(fetched);
        Assert.Equal(TicketCategories.OrdersAndBilling, fetched!.Category);
        Assert.Equal(TicketPriorities.Urgent, fetched.Priority);
    }

    [Fact]
    public async Task GetConversationsForCustomer_FiltersByIdOrEmailAndOptionalStatus()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var customerGuid = Guid.NewGuid().ToString();
        var customerEmail = "khachhang@gmail.com";

        var c1 = (await service.CreateConversationAsync(new CreateConversationRequest(customerGuid, "User 1", "Ticket 1"))).Value!;
        var c2 = (await service.CreateConversationAsync(new CreateConversationRequest(customerEmail, "User 1", "Ticket 2"))).Value!;
        await service.CreateConversationAsync(new CreateConversationRequest("other-customer", "Other", "Other ticket"));

        await service.CloseConversationAsync(c2.Id, customerGuid);

        var allMine = await service.GetConversationsForCustomerAsync(null, customerGuid, customerEmail);
        Assert.Equal(2, allMine.Count);
        Assert.Contains(allMine, c => c.Id == c1.Id);
        Assert.Contains(allMine, c => c.Id == c2.Id);

        var closedMine = await service.GetConversationsForCustomerAsync(ConversationStatuses.Closed, customerGuid, customerEmail);
        var onlyClosed = Assert.Single(closedMine);
        Assert.Equal(c2.Id, onlyClosed.Id);
    }
}
