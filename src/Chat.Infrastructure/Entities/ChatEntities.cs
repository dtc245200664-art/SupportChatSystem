using Chat.Contracts;

namespace Chat.Infrastructure.Entities;

public sealed class UserEntity
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = UserRoles.Customer;
    public string? Department { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
}

public sealed class ConversationEntity
{
    public Guid Id { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string? AgentId { get; set; }
    public string? AgentName { get; set; }
    public string? Subject { get; set; }
    public string Status { get; set; } = ConversationStatuses.Waiting;
    public string Category { get; set; } = TicketCategories.General;
    public string Priority { get; set; } = TicketPriorities.Normal;
    public int? Rating { get; set; }
    public string? RatingComment { get; set; }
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
    public List<ConversationNoteEntity> Notes { get; set; } = [];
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

public sealed class ConversationNoteEntity
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public string AuthorId { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string AuthorRole { get; set; } = UserRoles.Agent;
    public string Content { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    public ConversationEntity? Conversation { get; set; }
}
