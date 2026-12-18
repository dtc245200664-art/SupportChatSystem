using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Messaging;
using Chat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Chat.HistoryWorker;

public sealed class HistoryConsumerWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> rabbitOptions,
    ILogger<HistoryConsumerWorker> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = rabbitOptions.Value;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _conversationLocks = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await EnsureDatabaseReadyAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            IChannel? channel = null;

            try
            {
                var factory = RabbitMqTopology.CreateFactory(_options);
                connection = await factory.CreateConnectionAsync(stoppingToken);
                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await RabbitMqTopology.DeclareAsync(channel, stoppingToken);
                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, ea) =>
                {
                    await HandleDeliveryAsync(channel, ea, stoppingToken);
                };

                await channel.BasicConsumeAsync(
                    queue: MessagingTopology.HistoryQueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "HistoryWorker connected to RabbitMQ ({Host}:{Port}) and consuming queue '{Queue}'.",
                    _options.HostName, _options.Port, MessagingTopology.HistoryQueueName);

                var disconnectTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.ConnectionShutdownAsync += (_, _) =>
                {
                    disconnectTcs.TrySetResult();
                    return Task.CompletedTask;
                };

                using var reg = stoppingToken.Register(() => disconnectTcs.TrySetCanceled(stoppingToken));
                await disconnectTcs.Task;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "RabbitMQ connection failed. Retrying in 3 seconds...");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            finally
            {
                if (channel is not null) await channel.DisposeAsync();
                if (connection is not null) await connection.DisposeAsync();
            }
        }
    }

    private async Task HandleDeliveryAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken ct)
    {
        const int maxTransientAttempts = 3;

        try
        {
            var rawJson = Encoding.UTF8.GetString(ea.Body.Span);
            var envelope = JsonSerializer.Deserialize<ChatEventEnvelope>(rawJson);

            if (envelope is null)
            {
                logger.LogError("Invalid event payload on delivery {DeliveryTag}. Routing to DLQ.", ea.DeliveryTag);
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
                return;
            }

            for (var attempt = 1; attempt <= maxTransientAttempts; attempt++)
            {
                try
                {
                    await ProcessEventAsync(envelope, ct);
                    await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
                    return;
                }
                catch (JsonException)
                {
                    throw;
                }
                catch (InvalidOperationException)
                {
                    throw;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (attempt < maxTransientAttempts)
                {
                    var delayMs = attempt * 350;
                    logger.LogWarning(
                        ex,
                        "Transient error processing delivery {DeliveryTag} (attempt {Attempt}/{Max}). Retrying in {DelayMs}ms...",
                        ea.DeliveryTag, attempt, maxTransientAttempts, delayMs);
                    await Task.Delay(delayMs, ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logger.LogInformation("Stopping delivery {DeliveryTag} due to shutdown.", ea.DeliveryTag);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Malformed JSON on delivery {DeliveryTag}. Routing to DLQ.", ea.DeliveryTag);
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError(ex, "Permanent payload error on delivery {DeliveryTag}. Routing to DLQ.", ea.DeliveryTag);
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            var shouldRequeue = !ea.Redelivered;
            logger.LogError(
                ex,
                "Failed processing delivery {DeliveryTag} after retries (Redelivered={Redelivered}). {Action}.",
                ea.DeliveryTag, ea.Redelivered, shouldRequeue ? "Requeuing once" : "Routing to DLQ");
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: shouldRequeue, cancellationToken: ct);
        }
    }

    private async Task ProcessEventAsync(ChatEventEnvelope envelope, CancellationToken ct)
    {
        var convLock = _conversationLocks.GetOrAdd(envelope.ConversationId, _ => new SemaphoreSlim(1, 1));
        await convLock.WaitAsync(ct);
        try
        {
            await ProcessEventCoreAsync(envelope, ct);
        }
        finally
        {
            convLock.Release();
        }
    }

    private async Task ProcessEventCoreAsync(ChatEventEnvelope envelope, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();

        // Idempotency guard: skip duplicate deliveries
        var alreadyProcessed = await db.ConversationEventLogs
            .AnyAsync(e => e.EventId == envelope.EventId, ct);

        if (alreadyProcessed)
        {
            logger.LogInformation("Duplicate event {EventId} ({EventType}) skipped.", envelope.EventId, envelope.EventType);
            return;
        }

        var conversation = await db.Conversations
            .FirstOrDefaultAsync(c => c.Id == envelope.ConversationId, ct);

        if (conversation is null)
        {
            logger.LogWarning(
                "Conversation {ConversationId} does not exist in DB for event {EventType} ({EventId}); skipping and acknowledging to prevent poison loop.",
                envelope.ConversationId, envelope.EventType, envelope.EventId);
            return;
        }

        var now = DateTimeOffset.UtcNow;

        switch (envelope.EventType)
        {
            case nameof(MessageSentEvent):
            {
                var payload = JsonSerializer.Deserialize<MessageSentEvent>(envelope.PayloadJson)
                    ?? throw new InvalidOperationException("Invalid MessageSentEvent payload.");

                var messageExists = await db.Messages.AnyAsync(m => m.Id == payload.MessageId, ct);
                if (!messageExists)
                {
                    db.Messages.Add(new MessageEntity
                    {
                        Id = payload.MessageId,
                        ConversationId = payload.ConversationId,
                        SenderId = payload.SenderId,
                        SenderName = payload.SenderName,
                        SenderRole = payload.SenderRole,
                        Content = payload.Content,
                        SentAt = payload.SentAt,
                        PersistedAt = now
                    });

                    conversation.MessageCount += 1;
                    if (string.Equals(payload.SenderRole, SenderRoles.Agent, StringComparison.OrdinalIgnoreCase))
                    {
                        conversation.AgentMessageCount += 1;
                        conversation.FirstAgentReplyAt ??= payload.SentAt;
                    }
                    else if (string.Equals(payload.SenderRole, SenderRoles.Customer, StringComparison.OrdinalIgnoreCase))
                    {
                        conversation.CustomerMessageCount += 1;
                    }

                    if (!conversation.LastMessageAt.HasValue || payload.SentAt > conversation.LastMessageAt.Value)
                    {
                        conversation.LastMessageAt = payload.SentAt;
                    }
                }
                break;
            }

            case nameof(AgentJoinedEvent):
            {
                var payload = JsonSerializer.Deserialize<AgentJoinedEvent>(envelope.PayloadJson);
                if (payload is not null)
                {
                    conversation.AgentId ??= payload.AgentId;
                    conversation.AgentName ??= payload.AgentName;
                    conversation.JoinedAt ??= payload.JoinedAt;
                    if (conversation.Status == ConversationStatuses.Waiting)
                    {
                        conversation.Status = ConversationStatuses.Active;
                    }
                }
                break;
            }

            case nameof(ConversationClosedEvent):
            {
                var payload = JsonSerializer.Deserialize<ConversationClosedEvent>(envelope.PayloadJson);
                if (payload is not null)
                {
                    conversation.Status = ConversationStatuses.Closed;
                    conversation.ClosedAt ??= payload.ClosedAt;
                }
                break;
            }

            case nameof(ConversationTransferredEvent):
            {
                var payload = JsonSerializer.Deserialize<ConversationTransferredEvent>(envelope.PayloadJson);
                if (payload is not null)
                {
                    conversation.AgentId = payload.TargetAgentId;
                    conversation.AgentName = payload.TargetAgentName;
                }
                break;
            }

            case nameof(ConversationReopenedEvent):
            {
                var payload = JsonSerializer.Deserialize<ConversationReopenedEvent>(envelope.PayloadJson);
                if (payload is not null)
                {
                    if (conversation.Status == ConversationStatuses.Closed)
                    {
                        conversation.Status = ConversationStatuses.Active;
                        conversation.ClosedAt = null;
                    }
                }
                break;
            }

            case nameof(ConversationCreatedEvent):
                break;

            default:
                logger.LogWarning("Unhandled event type {EventType}. Logging audit entry only.", envelope.EventType);
                break;
        }

        db.ConversationEventLogs.Add(new ConversationEventLogEntity
        {
            Id = Guid.NewGuid(),
            EventId = envelope.EventId,
            ConversationId = envelope.ConversationId,
            EventType = envelope.EventType,
            PayloadJson = envelope.PayloadJson,
            OccurredAt = envelope.OccurredAt,
            ProcessedAt = now
        });

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Processed {EventType} ({EventId}) for conversation {ConversationId}.",
            envelope.EventType, envelope.EventId, envelope.ConversationId);
    }

    private async Task EnsureDatabaseReadyAsync(CancellationToken ct)
    {
        const int maxAttempts = 15;
        for (var attempt = 1; attempt <= maxAttempts && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
                await db.Database.EnsureCreatedAsync(ct);
                if (db.Database.IsNpgsql())
                {
                    await db.Database.ExecuteSqlRawAsync("""
                        ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "Category" character varying(100) NOT NULL DEFAULT 'General';
                        ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "Priority" character varying(32) NOT NULL DEFAULT 'Normal';
                        ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "Rating" integer NULL;
                        ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "RatingComment" character varying(1000) NULL;
                        CREATE TABLE IF NOT EXISTS conversation_notes (
                            "Id" uuid NOT NULL PRIMARY KEY,
                            "ConversationId" uuid NOT NULL REFERENCES conversations("Id") ON DELETE CASCADE,
                            "AuthorId" character varying(100) NOT NULL,
                            "AuthorName" character varying(200) NOT NULL,
                            "AuthorRole" character varying(32) NOT NULL,
                            "Content" character varying(2000) NOT NULL,
                            "CreatedAt" timestamp with time zone NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS "IX_conversation_notes_ConversationId_CreatedAt" ON conversation_notes ("ConversationId", "CreatedAt");
                        """, ct);
                }
                logger.LogInformation("HistoryWorker verified PostgreSQL schema.");
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger.LogWarning(ex, "Waiting for PostgreSQL (attempt {Attempt}/{Max})...", attempt, maxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}
