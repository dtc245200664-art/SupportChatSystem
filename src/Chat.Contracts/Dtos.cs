namespace Chat.Contracts;

public sealed record CreateConversationRequest(
    string CustomerId,
    string CustomerName,
    string? Subject = null);

public sealed record JoinConversationRequest(
    string AgentId,
    string AgentName);

public sealed record SendMessageRequest(
    string SenderId,
    string SenderName,
    string SenderRole,
    string Content);

public sealed record ConversationDto(
    Guid Id,
    string CustomerId,
    string CustomerName,
    string? AgentId,
    string? AgentName,
    string? Subject,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? JoinedAt,
    DateTimeOffset? ClosedAt,
    int MessageCount,
    int CustomerMessageCount,
    int AgentMessageCount,
    DateTimeOffset? FirstAgentReplyAt,
    DateTimeOffset? LastMessageAt);

public sealed record MessageDto(
    Guid Id,
    Guid ConversationId,
    string SenderId,
    string SenderName,
    string SenderRole,
    string Content,
    DateTimeOffset SentAt,
    DateTimeOffset? PersistedAt = null);

public sealed record ConversationEventLogDto(
    Guid Id,
    Guid ConversationId,
    string EventType,
    string Payload,
    DateTimeOffset OccurredAt,
    DateTimeOffset ProcessedAt);

public sealed record ConversationSummaryDto(
    Guid ConversationId,
    string Status,
    int TotalMessages,
    int CustomerMessages,
    int AgentMessages,
    double? FirstResponseSeconds,
    double? DurationSeconds,
    DateTimeOffset CreatedAt,
    DateTimeOffset? JoinedAt,
    DateTimeOffset? ClosedAt);

public sealed record ApiError(string Code, string Message);
