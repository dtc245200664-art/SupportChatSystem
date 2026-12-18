using Chat.Contracts;

namespace Chat.Infrastructure.Entities;

public sealed class ConversationEntity
{
    public Guid Id { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string? AgentId { get; set; }
    public string? AgentName { get; set; }
    public string? Subject { get; set; }
    public string Status { get; set; } = ConversationStatuses.Waiting;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? JoinedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    // Updated asynchronously by History Worker
    public int MessageCount { get; set; }
    public int CustomerMessageCount { get; set; }
    public int AgentMessageCount { get; set; }
    public DateTimeOffset? FirstAgentReplyAt { get; set; }
    public DateTimeOffset? LastMessageAt { get; set; }

    public List<MessageEntity> Messages { get; set; } = [];
    public List<ConversationEventLogEntity> EventLogs { get; set; } = [];
}

public sealed class MessageEntity
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public string SenderId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderRole { get; set; } = SenderRoles.Customer;
    public string Content { get; set; } = string.Empty;
    public DateTimeOffset SentAt { get; set; }
    public DateTimeOffset PersistedAt { get; set; }

    public ConversationEntity? Conversation { get; set; }
}

public sealed class ConversationEventLogEntity
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid ConversationId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }

    public ConversationEntity? Conversation { get; set; }
}
