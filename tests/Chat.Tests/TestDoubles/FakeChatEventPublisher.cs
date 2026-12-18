using Chat.Api.Messaging;

namespace Chat.Tests.TestDoubles;

public sealed record PublishedEvent(
    string RoutingKey,
    string EventType,
    Guid ConversationId,
    object Payload);

public sealed class FakeChatEventPublisher : IChatEventPublisher
{
    public List<PublishedEvent> Events { get; } = [];

    public Task PublishAsync<TPayload>(
        string routingKey,
        string eventType,
        Guid conversationId,
        TPayload payload,
        CancellationToken cancellationToken = default)
    {
        Events.Add(new PublishedEvent(routingKey, eventType, conversationId, payload!));
        return Task.CompletedTask;
    }

    public void Clear() => Events.Clear();
}
