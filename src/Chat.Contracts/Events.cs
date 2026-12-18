namespace Chat.Contracts;

public sealed record ChatEventEnvelope(
    Guid EventId,
    string EventType,
    Guid ConversationId,
    DateTimeOffset OccurredAt,
    string PayloadJson);

public sealed record ConversationCreatedEvent(
    Guid ConversationId,
    string CustomerId,
    string CustomerName,
    string? Subject,
    DateTimeOffset CreatedAt);

public sealed record AgentJoinedEvent(
    Guid ConversationId,
    string AgentId,
    string AgentName,
    DateTimeOffset JoinedAt);

public sealed record MessageSentEvent(
    Guid MessageId,
    Guid ConversationId,
    string SenderId,
    string SenderName,
    string SenderRole,
    string Content,
    DateTimeOffset SentAt);

public sealed record ConversationClosedEvent(
    Guid ConversationId,
    string? ClosedBy,
    DateTimeOffset ClosedAt);

public sealed record ConversationTransferredEvent(
    Guid ConversationId,
    string? FromAgentId,
    string? FromAgentName,
    string TargetAgentId,
    string TargetAgentName,
    string? TransferredBy,
    DateTimeOffset TransferredAt);

public sealed record ConversationReopenedEvent(
    Guid ConversationId,
    string? ReopenedBy,
    DateTimeOffset ReopenedAt);
