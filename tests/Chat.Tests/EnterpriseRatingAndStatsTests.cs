using Chat.Api.Services;
using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Chat.Tests;

public sealed class EnterpriseRatingAndStatsTests
{
    [Fact]
    public async Task RateConversation_OnClosedConversation_Succeeds_Persists_AndBroadcastsUpdate()
    {
        var (service, db, _, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-rate-1", "Phuong", "Ho tro don hang"))).Value!;
        await service.JoinConversationAsync(created.Id, new JoinConversationRequest("agent-1", "Lan"));
        await service.CloseConversationAsync(created.Id, "agent-1");

        hub.Clear();

        var rateResult = await service.RateConversationAsync(
            created.Id,
            new RateConversationRequest(5, "  Ho tro rat nhanh va nhiet tinh!  "));

        Assert.True(rateResult.IsSuccess);
        Assert.Equal(200, rateResult.StatusCode);
        Assert.NotNull(rateResult.Value);
        Assert.Equal(5, rateResult.Value!.Rating);
        Assert.Equal("Ho tro rat nhanh va nhiet tinh!", rateResult.Value.RatingComment);

        // Verify persisted in DB
        var persisted = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == created.Id);
        Assert.Equal(5, persisted.Rating);
        Assert.Equal("Ho tro rat nhanh va nhiet tinh!", persisted.RatingComment);

        // Verify SignalR ConversationUpdated broadcast to All
        var invocation = Assert.Single(hub.Invocations);
        Assert.Equal("All", invocation.Target);
        Assert.Equal(ChatHubEvents.ConversationUpdated, invocation.Method);
        var broadcastDto = Assert.IsType<ConversationDto>(Assert.Single(invocation.Arguments));
        Assert.Equal(5, broadcastDto.Rating);
        Assert.Equal("Ho tro rat nhanh va nhiet tinh!", broadcastDto.RatingComment);
    }

    [Fact]
    public async Task RateConversation_OnWaitingOrActiveConversation_Returns400()
    {
        var (service, db, _, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-rate-2", "Tuan"))).Value!;

        hub.Clear();

        // Waiting -> rejected with 400
        var waitingRate = await service.RateConversationAsync(created.Id, new RateConversationRequest(4, "Tot"));
        Assert.False(waitingRate.IsSuccess);
        Assert.Equal(400, waitingRate.StatusCode);
        Assert.Equal("CONVERSATION_NOT_CLOSED", waitingRate.Error?.Code);
        Assert.Empty(hub.Invocations);

        // Active -> rejected with 400
        await service.JoinConversationAsync(created.Id, new JoinConversationRequest("agent-2", "Minh"));
        hub.Clear();

        var activeRate = await service.RateConversationAsync(created.Id, new RateConversationRequest(5, "Tot"));
        Assert.False(activeRate.IsSuccess);
        Assert.Equal(400, activeRate.StatusCode);
        Assert.Equal("CONVERSATION_NOT_CLOSED", activeRate.Error?.Code);
        Assert.Empty(hub.Invocations);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(100)]
    public async Task RateConversation_RatingOutsideOneToFive_Returns400(int invalidRating)
    {
        var (service, db, _, hub) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var created = (await service.CreateConversationAsync(
            new CreateConversationRequest("cust-rate-3", "Vy"))).Value!;
        await service.CloseConversationAsync(created.Id, "cust-rate-3");
        hub.Clear();

        var result = await service.RateConversationAsync(created.Id, new RateConversationRequest(invalidRating, "Invalid"));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("INVALID_RATING", result.Error?.Code);
        Assert.Empty(hub.Invocations);
    }

    [Fact]
    public async Task RateConversation_UnknownConversation_Returns404()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.RateConversationAsync(Guid.NewGuid(), new RateConversationRequest(5));

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("CONVERSATION_NOT_FOUND", result.Error?.Code);
    }

    [Fact]
    public async Task GetOverviewStats_ComputesStatusCounts_AverageFirstResponse_AverageRating_AndOnlineAgents()
    {
        var presence = new PresenceTracker();
        // Agent 1 has two browser tabs (same agentKey -> counts as 1 online agent); Agent 2 has one tab
        presence.AgentConnected("conn-1a", "lan.agent@support.vn");
        presence.AgentConnected("conn-1b", "LAN.AGENT@SUPPORT.VN");
        presence.AgentConnected("conn-2a", "minh.agent@support.vn");

        var (service, db, _, _) = TestDbFactory.CreateChatService(presenceTracker: presence);
        await using var _ = db;

        var t0 = new DateTimeOffset(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);

        db.Conversations.AddRange(
            // Waiting (no first reply, no rating)
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c-wait",
                CustomerName = "Wait User",
                Status = ConversationStatuses.Waiting,
                CreatedAt = t0,
                MessageCount = 1
            },
            // Active (first reply in 30s, no rating)
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c-active",
                CustomerName = "Active User",
                AgentId = "lan.agent@support.vn",
                AgentName = "Lan",
                Status = ConversationStatuses.Active,
                CreatedAt = t0,
                JoinedAt = t0.AddSeconds(10),
                FirstAgentReplyAt = t0.AddSeconds(30),
                MessageCount = 4
            },
            // Closed #1 (first reply in 15s, rating 5)
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c-closed-1",
                CustomerName = "Closed User 1",
                AgentId = "lan.agent@support.vn",
                AgentName = "Lan",
                Status = ConversationStatuses.Closed,
                CreatedAt = t0,
                JoinedAt = t0.AddSeconds(5),
                FirstAgentReplyAt = t0.AddSeconds(15),
                ClosedAt = t0.AddMinutes(5),
                MessageCount = 6,
                Rating = 5,
                RatingComment = "Xuat sac"
            },
            // Closed #2 (first reply in 45s, rating 4)
            new ConversationEntity
            {
                Id = Guid.NewGuid(),
                CustomerId = "c-closed-2",
                CustomerName = "Closed User 2",
                AgentId = "minh.agent@support.vn",
                AgentName = "Minh",
                Status = ConversationStatuses.Closed,
                CreatedAt = t0,
                JoinedAt = t0.AddSeconds(20),
                FirstAgentReplyAt = t0.AddSeconds(45),
                ClosedAt = t0.AddMinutes(8),
                MessageCount = 3,
                Rating = 4
            });

        await db.SaveChangesAsync();

        var stats = await service.GetOverviewStatsAsync();

        Assert.Equal(4, stats.TotalConversations);
        Assert.Equal(1, stats.WaitingCount);
        Assert.Equal(1, stats.ActiveCount);
        Assert.Equal(2, stats.ClosedCount);
        Assert.Equal(14, stats.TotalMessages);
        // Average first response: (30 + 15 + 45) / 3 = 30.0
        Assert.Equal(30.0, stats.AverageFirstResponseSeconds);
        // Average rating: (5 + 4) / 2 = 4.5
        Assert.Equal(4.5, stats.AverageRating);
        Assert.Equal(2, stats.OnlineAgents);

        // Disconnect one tab of Agent 1 -> still 2 online agents; disconnect second tab -> 1 online agent
        presence.ConnectionDisconnected("conn-1a");
        Assert.Equal(2, (await service.GetOverviewStatsAsync()).OnlineAgents);

        presence.ConnectionDisconnected("conn-1b");
        Assert.Equal(1, (await service.GetOverviewStatsAsync()).OnlineAgents);
    }

    [Fact]
    public async Task GetOverviewStats_WhenDatabaseEmpty_ReturnsZerosAndNullAverages()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var stats = await service.GetOverviewStatsAsync();

        Assert.Equal(0, stats.TotalConversations);
        Assert.Equal(0, stats.WaitingCount);
        Assert.Equal(0, stats.ActiveCount);
        Assert.Equal(0, stats.ClosedCount);
        Assert.Equal(0, stats.TotalMessages);
        Assert.Null(stats.AverageFirstResponseSeconds);
        Assert.Null(stats.AverageRating);
        Assert.Equal(0, stats.OnlineAgents);
    }
}
