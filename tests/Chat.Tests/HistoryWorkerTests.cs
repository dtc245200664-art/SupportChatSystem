using System.Reflection;
using System.Text.Json;
using Chat.Api.Services;
using Chat.Contracts;
using Chat.HistoryWorker;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Messaging;
using Chat.Infrastructure.Persistence;
using Chat.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Chat.Tests;

public sealed class HistoryWorkerTests
{
    private static readonly MethodInfo ProcessEventMethod =
        typeof(HistoryConsumerWorker).GetMethod("ProcessEventAsync", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("ProcessEventAsync method not found on HistoryConsumerWorker.");

    private static HistoryConsumerWorker CreateWorker(IServiceProvider sp) =>
        new(
            sp.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new RabbitMqOptions()),
            NullLogger<HistoryConsumerWorker>.Instance);

    private static Task InvokeProcessEventAsync(HistoryConsumerWorker worker, ChatEventEnvelope envelope) =>
        (Task)ProcessEventMethod.Invoke(worker, [envelope, CancellationToken.None])!;

    private static ChatEventEnvelope Wrap<TPayload>(Guid eventId, string eventType, Guid conversationId, TPayload payload, DateTimeOffset occurredAt) =>
        new(
            EventId: eventId,
            EventType: eventType,
            ConversationId: conversationId,
            OccurredAt: occurredAt,
            PayloadJson: JsonSerializer.Serialize(payload));

    [Fact]
    public async Task ProcessEvent_PersistsMessages_AndUpdatesSummaryStatsAccurately()
    {
        var dbName = $"HistoryStats_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var worker = CreateWorker(sp);

        var conversationId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero);
        var t1 = t0.AddSeconds(10);
        var t2 = t0.AddSeconds(25);
        var t3 = t0.AddSeconds(40);
        var t4 = t0.AddSeconds(55);
        var t5 = t0.AddSeconds(90);

        // Seed conversation created by API
        using (var seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ChatDbContext>();
            db.Conversations.Add(new ConversationEntity
            {
                Id = conversationId,
                CustomerId = "cust-30",
                CustomerName = "Quang",
                Subject = "Bao hanh",
                Status = ConversationStatuses.Waiting,
                CreatedAt = t0
            });
            await db.SaveChangesAsync();
        }

        // 1. ConversationCreatedEvent
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(ConversationCreatedEvent),
            conversationId,
            new ConversationCreatedEvent(conversationId, "cust-30", "Quang", "Bao hanh", t0),
            t0));

        // 2. Customer message #1
        var msg1Id = Guid.NewGuid();
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(MessageSentEvent),
            conversationId,
            new MessageSentEvent(msg1Id, conversationId, "cust-30", "Quang", SenderRoles.Customer, "San pham bi loi", t1),
            t1));

        // 3. AgentJoinedEvent
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(AgentJoinedEvent),
            conversationId,
            new AgentJoinedEvent(conversationId, "agent-30", "Support 30", t1.AddSeconds(5)),
            t1.AddSeconds(5)));

        // 4. Agent reply #1 (should set FirstAgentReplyAt = t2)
        var msg2Id = Guid.NewGuid();
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(MessageSentEvent),
            conversationId,
            new MessageSentEvent(msg2Id, conversationId, "agent-30", "Support 30", SenderRoles.Agent, "Chao ban, vui long gui ma don", t2),
            t2));

        // 5. Customer message #2
        var msg3Id = Guid.NewGuid();
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(MessageSentEvent),
            conversationId,
            new MessageSentEvent(msg3Id, conversationId, "cust-30", "Quang", SenderRoles.Customer, "Ma don DH123", t3),
            t3));

        // 6. Agent reply #2 (must NOT overwrite FirstAgentReplyAt)
        var msg4Id = Guid.NewGuid();
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(MessageSentEvent),
            conversationId,
            new MessageSentEvent(msg4Id, conversationId, "agent-30", "Support 30", SenderRoles.Agent, "Minh da tiep nhan bao hanh", t4),
            t4));

        // 7. ConversationClosedEvent
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(ConversationClosedEvent),
            conversationId,
            new ConversationClosedEvent(conversationId, "agent-30", t5),
            t5));

        // Assert persisted DB state and ChatService read APIs
        using var verifyScope = sp.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ChatDbContext>();

        var conv = await verifyDb.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId);
        Assert.Equal(ConversationStatuses.Closed, conv.Status);
        Assert.Equal("agent-30", conv.AgentId);
        Assert.Equal("Support 30", conv.AgentName);
        Assert.Equal(4, conv.MessageCount);
        Assert.Equal(2, conv.CustomerMessageCount);
        Assert.Equal(2, conv.AgentMessageCount);
        Assert.Equal(t2, conv.FirstAgentReplyAt);
        Assert.Equal(t4, conv.LastMessageAt);
        Assert.Equal(t5, conv.ClosedAt);

        var messages = await verifyDb.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.SentAt)
            .ToListAsync();
        Assert.Equal(4, messages.Count);
        Assert.Equal([msg1Id, msg2Id, msg3Id, msg4Id], messages.Select(m => m.Id).ToArray());
        Assert.All(messages, m => Assert.NotEqual(default, m.PersistedAt));

        var logs = await verifyDb.ConversationEventLogs.AsNoTracking()
            .Where(e => e.ConversationId == conversationId)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync();
        Assert.Equal(7, logs.Count);

        // Verify ChatService.GetSummaryAsync, GetMessagesAsync, GetEventLogsAsync
        var chatService = new ChatService(
            verifyDb,
            new FakeChatEventPublisher(),
            new FakeHubContext(),
            NullLogger<ChatService>.Instance);

        var summary = await chatService.GetSummaryAsync(conversationId);
        Assert.NotNull(summary);
        Assert.Equal(4, summary!.TotalMessages);
        Assert.Equal(2, summary.CustomerMessages);
        Assert.Equal(2, summary.AgentMessages);
        Assert.Equal(25.0, summary.FirstResponseSeconds);
        Assert.Equal(90.0, summary.DurationSeconds);

        var historyResult = await chatService.GetMessagesAsync(conversationId);
        Assert.True(historyResult.IsSuccess);
        Assert.Equal(4, historyResult.Value!.Count);

        var auditResult = await chatService.GetEventLogsAsync(conversationId);
        Assert.True(auditResult.IsSuccess);
        Assert.Equal(7, auditResult.Value!.Count);
    }

    [Fact]
    public async Task ProcessEvent_DuplicateEventId_IsIdempotent_AndDoesNotDoubleCount()
    {
        var dbName = $"HistoryIdempotency_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var worker = CreateWorker(sp);

        var conversationId = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow;

        using (var seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ChatDbContext>();
            db.Conversations.Add(new ConversationEntity
            {
                Id = conversationId,
                CustomerId = "cust-31",
                CustomerName = "Huy",
                Status = ConversationStatuses.Active,
                CreatedAt = t0
            });
            await db.SaveChangesAsync();
        }

        var duplicateEventId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var sentAt = t0.AddSeconds(5);
        var envelope = Wrap(
            duplicateEventId,
            nameof(MessageSentEvent),
            conversationId,
            new MessageSentEvent(messageId, conversationId, "agent-31", "Agent 31", SenderRoles.Agent, "Xin chao", sentAt),
            sentAt);

        // Process the exact same EventId twice (simulating RabbitMQ at-least-once redelivery)
        await InvokeProcessEventAsync(worker, envelope);
        await InvokeProcessEventAsync(worker, envelope);

        using var verifyScope = sp.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<ChatDbContext>();

        var conv = await dbVerify.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId);
        Assert.Equal(1, conv.MessageCount);
        Assert.Equal(0, conv.CustomerMessageCount);
        Assert.Equal(1, conv.AgentMessageCount);
        Assert.Equal(sentAt, conv.FirstAgentReplyAt);

        Assert.Equal(1, await dbVerify.Messages.CountAsync(m => m.ConversationId == conversationId));
        Assert.Equal(1, await dbVerify.ConversationEventLogs.CountAsync(e => e.EventId == duplicateEventId));
    }

    [Fact]
    public async Task ProcessEvent_DuplicateMessageIdWithNewEventId_DoesNotDuplicateMessageOrStats()
    {
        var dbName = $"HistoryDupMsg_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var worker = CreateWorker(sp);

        var conversationId = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow;

        using (var seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ChatDbContext>();
            db.Conversations.Add(new ConversationEntity
            {
                Id = conversationId,
                CustomerId = "cust-32",
                CustomerName = "Trang",
                Status = ConversationStatuses.Active,
                CreatedAt = t0
            });
            await db.SaveChangesAsync();
        }

        var sharedMessageId = Guid.NewGuid();
        var payload = new MessageSentEvent(sharedMessageId, conversationId, "cust-32", "Trang", SenderRoles.Customer, "Test", t0.AddSeconds(2));

        await InvokeProcessEventAsync(worker, Wrap(Guid.NewGuid(), nameof(MessageSentEvent), conversationId, payload, t0.AddSeconds(2)));
        await InvokeProcessEventAsync(worker, Wrap(Guid.NewGuid(), nameof(MessageSentEvent), conversationId, payload, t0.AddSeconds(3)));

        using var verifyScope = sp.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<ChatDbContext>();

        var conv = await dbVerify.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId);
        Assert.Equal(1, conv.MessageCount);
        Assert.Equal(1, conv.CustomerMessageCount);
        Assert.Equal(1, await dbVerify.Messages.CountAsync(m => m.Id == sharedMessageId));
    }

    [Fact]
    public async Task ProcessEvent_UnknownConversation_SkipsSafelyWithoutThrowing()
    {
        var dbName = $"HistoryUnknownConv_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var worker = CreateWorker(sp);

        var missingConvId = Guid.NewGuid();
        var envelope = Wrap(
            Guid.NewGuid(),
            nameof(MessageSentEvent),
            missingConvId,
            new MessageSentEvent(Guid.NewGuid(), missingConvId, "cust-x", "Ghost", SenderRoles.Customer, "Hello", DateTimeOffset.UtcNow),
            DateTimeOffset.UtcNow);

        await InvokeProcessEventAsync(worker, envelope);

        using var verifyScope = sp.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<ChatDbContext>();
        Assert.Equal(0, await dbVerify.Messages.CountAsync());
        Assert.Equal(0, await dbVerify.ConversationEventLogs.CountAsync());
    }

    [Fact]
    public async Task ProcessEvent_ConcurrentMessagesForSameConversation_NoLostUpdates()
    {
        var dbName = $"HistoryConcurrent_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var worker = CreateWorker(sp);

        var conversationId = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow;

        using (var seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ChatDbContext>();
            db.Conversations.Add(new ConversationEntity
            {
                Id = conversationId,
                CustomerId = "cust-conc",
                CustomerName = "Concurrent User",
                Status = ConversationStatuses.Active,
                CreatedAt = t0
            });
            await db.SaveChangesAsync();
        }

        var tasks = Enumerable.Range(0, 10).Select(i =>
        {
            var role = i % 2 == 0 ? SenderRoles.Customer : SenderRoles.Agent;
            var payload = new MessageSentEvent(
                Guid.NewGuid(),
                conversationId,
                role == SenderRoles.Customer ? "cust-conc" : "agt-conc",
                role,
                role,
                $"Concurrent msg #{i}",
                t0.AddMilliseconds(i * 100));
            return InvokeProcessEventAsync(worker, Wrap(Guid.NewGuid(), nameof(MessageSentEvent), conversationId, payload, payload.SentAt));
        });

        await Task.WhenAll(tasks);

        using var verifyScope = sp.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var conv = await dbVerify.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId);

        Assert.Equal(10, conv.MessageCount);
        Assert.Equal(5, conv.CustomerMessageCount);
        Assert.Equal(5, conv.AgentMessageCount);
        Assert.Equal(10, await dbVerify.Messages.CountAsync(m => m.ConversationId == conversationId));
    }

    [Fact]
    public async Task ProcessEvent_ConversationTransferredAndReopened_UpdatesStateAndAuditLogsIdempotently()
    {
        var dbName = $"HistoryTransferReopen_{Guid.NewGuid():N}";
        await using var sp = TestDbFactory.CreateServiceProvider(dbName);
        var worker = CreateWorker(sp);

        var conversationId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 6, 5, 9, 0, 0, TimeSpan.Zero);
        var tTransfer = t0.AddMinutes(2);
        var tClose = t0.AddMinutes(5);
        var tReopen = t0.AddMinutes(10);

        using (var seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ChatDbContext>();
            db.Conversations.Add(new ConversationEntity
            {
                Id = conversationId,
                CustomerId = "cust-tr-reopen",
                CustomerName = "Minh Khoi",
                AgentId = "agent-lan",
                AgentName = "Tu van vien Lan",
                Status = ConversationStatuses.Active,
                CreatedAt = t0,
                JoinedAt = t0.AddSeconds(10)
            });
            await db.SaveChangesAsync();
        }

        // 1. ConversationTransferredEvent (processed twice with same EventId -> idempotent)
        var transferEventId = Guid.NewGuid();
        var transferEnvelope = Wrap(
            transferEventId,
            nameof(ConversationTransferredEvent),
            conversationId,
            new ConversationTransferredEvent(
                conversationId,
                "agent-lan",
                "Tu van vien Lan",
                "agent-minh",
                "Tu van vien Minh",
                "admin@support.vn",
                tTransfer),
            tTransfer);

        await InvokeProcessEventAsync(worker, transferEnvelope);
        await InvokeProcessEventAsync(worker, transferEnvelope);

        // 2. ConversationClosedEvent -> marks Closed
        await InvokeProcessEventAsync(worker, Wrap(
            Guid.NewGuid(),
            nameof(ConversationClosedEvent),
            conversationId,
            new ConversationClosedEvent(conversationId, "agent-minh", tClose),
            tClose));

        // 3. ConversationReopenedEvent (processed twice with same EventId -> idempotent)
        var reopenEventId = Guid.NewGuid();
        var reopenEnvelope = Wrap(
            reopenEventId,
            nameof(ConversationReopenedEvent),
            conversationId,
            new ConversationReopenedEvent(conversationId, "admin@support.vn", tReopen),
            tReopen);

        await InvokeProcessEventAsync(worker, reopenEnvelope);
        await InvokeProcessEventAsync(worker, reopenEnvelope);

        using var verifyScope = sp.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<ChatDbContext>();

        var conv = await dbVerify.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId);
        Assert.Equal("agent-minh", conv.AgentId);
        Assert.Equal("Tu van vien Minh", conv.AgentName);
        Assert.Equal(ConversationStatuses.Active, conv.Status);
        Assert.Null(conv.ClosedAt);

        var logs = await dbVerify.ConversationEventLogs.AsNoTracking()
            .Where(e => e.ConversationId == conversationId)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync();

        Assert.Equal(3, logs.Count);
        Assert.Equal(nameof(ConversationTransferredEvent), logs[0].EventType);
        Assert.Equal(transferEventId, logs[0].EventId);
        Assert.Equal(nameof(ConversationClosedEvent), logs[1].EventType);
        Assert.Equal(nameof(ConversationReopenedEvent), logs[2].EventType);
        Assert.Equal(reopenEventId, logs[2].EventId);
    }
}
