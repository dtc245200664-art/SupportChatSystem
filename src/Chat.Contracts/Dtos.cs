namespace Chat.Contracts;

public sealed record CreateConversationRequest(
    string CustomerId,
    string CustomerName,
    string? Subject = null,
    string? Category = null,
    string? Priority = null);

public sealed record JoinConversationRequest(
    string AgentId,
    string AgentName);

public sealed record SendMessageRequest(
    string SenderId,
    string SenderName,
    string SenderRole,
    string Content);

public sealed record RateConversationRequest(
    int Rating,
    string? Comment = null);

public sealed record CreateConversationNoteRequest(
    string Content,
    string? AuthorId = null,
    string? AuthorName = null,
    string? AuthorRole = null);

public sealed record ConversationNoteDto(
    Guid Id,
    Guid ConversationId,
    string AuthorId,
    string AuthorName,
    string AuthorRole,
    string Content,
    DateTimeOffset CreatedAt);

public sealed record TransferConversationRequest(
    string TargetAgentId,
    string TargetAgentName,
    string? TransferredBy = null);

public sealed record ReopenConversationRequest(
    string? ReopenedBy = null);

public sealed record ConversationExportDto(
    ConversationDto Conversation,
    ConversationSummaryDto Summary,
    IReadOnlyList<MessageDto> Messages);

public sealed record CreateAgentRequest(
    string Email,
    string FullName,
    string Password,
    string? Department = null);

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
    DateTimeOffset? LastMessageAt,
    string Category = TicketCategories.General,
    string Priority = TicketPriorities.Normal,
    int? Rating = null,
    string? RatingComment = null);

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

public sealed record RegisterRequest(
    string Email,
    string FullName,
    string Password);

public sealed record LoginRequest(
    string Email,
    string Password);

public sealed record UserDto(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    string? Department,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    UserDto User);

public sealed record AgentSummaryDto(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    string? Department,
    int ActiveConversationCount,
    DateTimeOffset? LastLoginAt);

public sealed record OverviewStatsDto(
    int TotalConversations,
    int WaitingCount,
    int ActiveCount,
    int ClosedCount,
    int TotalMessages,
    double? AverageFirstResponseSeconds,
    double? AverageRating,
    int OnlineAgents);

public sealed record ApiError(string Code, string Message);
