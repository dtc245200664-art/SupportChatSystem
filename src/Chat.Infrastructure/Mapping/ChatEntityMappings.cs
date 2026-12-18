using Chat.Contracts;
using Chat.Infrastructure.Entities;

namespace Chat.Infrastructure.Mapping;

public static class ChatEntityMappings
{
    public static UserDto ToDto(this UserEntity entity) => new(
        Id: entity.Id,
        Email: entity.Email,
        FullName: entity.FullName,
        Role: entity.Role,
        Department: entity.Department,
        CreatedAt: entity.CreatedAt,
        LastLoginAt: entity.LastLoginAt);

    public static ConversationDto ToDto(this ConversationEntity entity) => new(
        Id: entity.Id,
        CustomerId: entity.CustomerId,
        CustomerName: entity.CustomerName,
        AgentId: entity.AgentId,
        AgentName: entity.AgentName,
        Subject: entity.Subject,
        Status: entity.Status,
        CreatedAt: entity.CreatedAt,
        JoinedAt: entity.JoinedAt,
        ClosedAt: entity.ClosedAt,
        MessageCount: entity.MessageCount,
        CustomerMessageCount: entity.CustomerMessageCount,
        AgentMessageCount: entity.AgentMessageCount,
        FirstAgentReplyAt: entity.FirstAgentReplyAt,
        LastMessageAt: entity.LastMessageAt,
        Category: entity.Category,
        Priority: entity.Priority,
        Rating: entity.Rating,
        RatingComment: entity.RatingComment);

    public static MessageDto ToDto(this MessageEntity entity) => new(
        Id: entity.Id,
        ConversationId: entity.ConversationId,
        SenderId: entity.SenderId,
        SenderName: entity.SenderName,
        SenderRole: entity.SenderRole,
        Content: entity.Content,
        SentAt: entity.SentAt,
        PersistedAt: entity.PersistedAt);

    public static ConversationEventLogDto ToDto(this ConversationEventLogEntity entity) => new(
        Id: entity.Id,
        ConversationId: entity.ConversationId,
        EventType: entity.EventType,
        Payload: entity.PayloadJson,
        OccurredAt: entity.OccurredAt,
        ProcessedAt: entity.ProcessedAt);

    public static ConversationNoteDto ToDto(this ConversationNoteEntity entity) => new(
        Id: entity.Id,
        ConversationId: entity.ConversationId,
        AuthorId: entity.AuthorId,
        AuthorName: entity.AuthorName,
        AuthorRole: entity.AuthorRole,
        Content: entity.Content,
        CreatedAt: entity.CreatedAt);

    public static ConversationSummaryDto ToSummaryDto(this ConversationEntity entity)
    {
        double? firstResponseSeconds = entity.FirstAgentReplyAt.HasValue
            ? Math.Round((entity.FirstAgentReplyAt.Value - entity.CreatedAt).TotalSeconds, 2)
            : null;

        double? durationSeconds = entity.ClosedAt.HasValue
            ? Math.Round((entity.ClosedAt.Value - entity.CreatedAt).TotalSeconds, 2)
            : null;

        return new ConversationSummaryDto(
            ConversationId: entity.Id,
            Status: entity.Status,
            TotalMessages: entity.MessageCount,
            CustomerMessages: entity.CustomerMessageCount,
            AgentMessages: entity.AgentMessageCount,
            FirstResponseSeconds: firstResponseSeconds,
            DurationSeconds: durationSeconds,
            CreatedAt: entity.CreatedAt,
            JoinedAt: entity.JoinedAt,
            ClosedAt: entity.ClosedAt);
    }
}
