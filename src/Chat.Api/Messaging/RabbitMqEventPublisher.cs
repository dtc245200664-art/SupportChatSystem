using System.Text;
using System.Text.Json;
using Chat.Contracts;
using Chat.Infrastructure.Messaging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Chat.Api.Messaging;

public interface IChatEventPublisher
{
    Task PublishAsync<TPayload>(
        string routingKey,
        string eventType,
        Guid conversationId,
        TPayload payload,
        CancellationToken cancellationToken = default);
}

public sealed class RabbitMqEventPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqEventPublisher> logger) : IChatEventPublisher, IAsyncDisposable
{
    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _sync = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;

    public async Task PublishAsync<TPayload>(
        string routingKey,
        string eventType,
        Guid conversationId,
        TPayload payload,
        CancellationToken cancellationToken = default)
    {
        var envelope = new ChatEventEnvelope(
            EventId: Guid.NewGuid(),
            EventType: eventType,
            ConversationId: conversationId,
            OccurredAt: DateTimeOffset.UtcNow,
            PayloadJson: JsonSerializer.Serialize(payload));

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope));

        await _sync.WaitAsync(cancellationToken);
        try
        {
            await EnsureConnectedAsync(cancellationToken);

            var props = new BasicProperties
            {
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                MessageId = envelope.EventId.ToString(),
                Type = eventType,
                Timestamp = new AmqpTimestamp(envelope.OccurredAt.ToUnixTimeSeconds())
            };

            await _channel!.BasicPublishAsync(
                exchange: MessagingTopology.ExchangeName,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: props,
                body: body,
                cancellationToken: cancellationToken);

            logger.LogInformation(
                "Published {EventType} ({EventId}) for conversation {ConversationId} -> {RoutingKey}",
                eventType, envelope.EventId, conversationId, routingKey);
        }
        finally
        {
            _sync.Release();
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return;
        }

        if (_channel is not null)
        {
            await _channel.DisposeAsync();
            _channel = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        var factory = RabbitMqTopology.CreateFactory(_options);
        _connection = await factory.CreateConnectionAsync(cancellationToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await RabbitMqTopology.DeclareAsync(_channel, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _sync.Dispose();
    }
}
