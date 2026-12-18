using System.Collections.Concurrent;
using Chat.Api.Hubs;
using Chat.Api.Messaging;
using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Mapping;
using Chat.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Chat.Api.Services;

public sealed record ServiceResult<T>(bool IsSuccess, T? Value, ApiError? Error, int StatusCode = 200)
{
    public static ServiceResult<T> Ok(T value, int statusCode = 200) => new(true, value, null, statusCode);
    public static ServiceResult<T> Fail(string code, string message, int statusCode) =>
        new(false, default, new ApiError(code, message), statusCode);
}

public interface IChatService
{
    Task<ServiceResult<ConversationDto>> CreateConversationAsync(CreateConversationRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<ConversationDto>> GetConversationsAsync(string? status, CancellationToken ct = default);
    Task<ConversationDto?> GetConversationByIdAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesAsync(Guid conversationId, CancellationToken ct = default);
    Task<ConversationSummaryDto?> GetSummaryAsync(Guid conversationId, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<ConversationEventLogDto>>> GetEventLogsAsync(Guid conversationId, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> JoinConversationAsync(Guid conversationId, JoinConversationRequest request, CancellationToken ct = default);
    Task<ServiceResult<MessageDto>> SendMessageAsync(Guid conversationId, SendMessageRequest request, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> CloseConversationAsync(Guid conversationId, string? closedBy = null, CancellationToken ct = default);
}

public sealed class ChatService(
    ChatDbContext db,
    IChatEventPublisher publisher,
    IHubContext<ChatHub> hubContext,
    ILogger<ChatService> logger) : IChatService
{
    private const int MaxIdLength = 100;
    private const int MaxNameLength = 200;
    private const int MaxSubjectLength = 300;
    private const int MaxContentLength = 4000;

    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> ConversationStateLocks = new();

    public async Task<ServiceResult<ConversationDto>> CreateConversationAsync(
        CreateConversationRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerId) || string.IsNullOrWhiteSpace(request.CustomerName))
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_CONVERSATION",
                "Thieu ma khach hang hoac ten khach hang.",
                StatusCodes.Status400BadRequest);
        }

        var customerId = request.CustomerId.Trim();
        var customerName = request.CustomerName.Trim();
        var subject = string.IsNullOrWhiteSpace(request.Subject) ? null : request.Subject.Trim();

        if (customerId.Length > MaxIdLength || customerName.Length > MaxNameLength || (subject?.Length > MaxSubjectLength))
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_CONVERSATION",
                $"Vuot qua do dai cho phep (CustomerId <= {MaxIdLength}, CustomerName <= {MaxNameLength}, Subject <= {MaxSubjectLength}).",
                StatusCodes.Status400BadRequest);
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new ConversationEntity
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            CustomerName = customerName,
            Subject = subject,
            Status = ConversationStatuses.Waiting,
            CreatedAt = now
        };

        db.Conversations.Add(entity);
        await db.SaveChangesAsync(ct);

        var dto = entity.ToDto();

        await publisher.PublishAsync(
            MessagingTopology.ConversationCreatedRoutingKey,
            nameof(ConversationCreatedEvent),
            entity.Id,
            new ConversationCreatedEvent(entity.Id, entity.CustomerId, entity.CustomerName, entity.Subject, entity.CreatedAt),
            ct);

        await hubContext.Clients.All.SendAsync(ChatHubEvents.ConversationUpdated, dto, ct);

        return ServiceResult<ConversationDto>.Ok(dto, StatusCodes.Status201Created);
    }

    public async Task<IReadOnlyList<ConversationDto>> GetConversationsAsync(string? status, CancellationToken ct = default)
    {
        IQueryable<ConversationEntity> query = db.Conversations.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToLowerInvariant();
            query = query.Where(c => c.Status.ToLower() == normalized);
        }

        var items = await query
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        return items.Select(c => c.ToDto()).ToList();
    }

    public async Task<ConversationDto?> GetConversationByIdAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        return entity?.ToDto();
    }

    public async Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesAsync(Guid conversationId, CancellationToken ct = default)
    {
        var exists = await db.Conversations.AsNoTracking().AnyAsync(c => c.Id == conversationId, ct);
        if (!exists)
        {
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail(
                "CONVERSATION_NOT_FOUND",
                "Khong tim thay phien ho tro.",
                StatusCodes.Status404NotFound);
        }

        var messages = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.SentAt)
            .ToListAsync(ct);

        return ServiceResult<IReadOnlyList<MessageDto>>.Ok(messages.Select(m => m.ToDto()).ToList());
    }

    public async Task<ConversationSummaryDto?> GetSummaryAsync(Guid conversationId, CancellationToken ct = default)
    {
        var entity = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == conversationId, ct);
        return entity?.ToSummaryDto();
    }

    public async Task<ServiceResult<IReadOnlyList<ConversationEventLogDto>>> GetEventLogsAsync(
        Guid conversationId,
        CancellationToken ct = default)
    {
        var exists = await db.Conversations.AsNoTracking().AnyAsync(c => c.Id == conversationId, ct);
        if (!exists)
        {
            return ServiceResult<IReadOnlyList<ConversationEventLogDto>>.Fail(
                "CONVERSATION_NOT_FOUND",
                "Khong tim thay phien ho tro.",
                StatusCodes.Status404NotFound);
        }

        var logs = await db.ConversationEventLogs.AsNoTracking()
            .Where(e => e.ConversationId == conversationId)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync(ct);

        return ServiceResult<IReadOnlyList<ConversationEventLogDto>>.Ok(logs.Select(e => e.ToDto()).ToList());
    }

    public async Task<ServiceResult<ConversationDto>> JoinConversationAsync(
        Guid conversationId,
        JoinConversationRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.AgentId) || string.IsNullOrWhiteSpace(request.AgentName))
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_AGENT",
                "Thieu thong tin nhan vien tu van.",
                StatusCodes.Status400BadRequest);
        }

        var agentId = request.AgentId.Trim();
        var agentName = request.AgentName.Trim();
        if (agentId.Length > MaxIdLength || agentName.Length > MaxNameLength)
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_AGENT",
                $"Vuot qua do dai cho phep (AgentId <= {MaxIdLength}, AgentName <= {MaxNameLength}).",
                StatusCodes.Status400BadRequest);
        }

        var stateLock = ConversationStateLocks.GetOrAdd(conversationId, _ => new SemaphoreSlim(1, 1));
        await stateLock.WaitAsync(ct);
        ConversationDto dto;
        DateTimeOffset joinedAt;
        try
        {
            var entity = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct);
            if (entity is null)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "CONVERSATION_NOT_FOUND",
                    "Khong tim thay phien ho tro.",
                    StatusCodes.Status404NotFound);
            }

            if (entity.Status != ConversationStatuses.Waiting)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "INVALID_STATE",
                    "Chi co the tham gia phien dang o trang thai Waiting.",
                    StatusCodes.Status400BadRequest);
            }

            joinedAt = DateTimeOffset.UtcNow;
            entity.AgentId = agentId;
            entity.AgentName = agentName;
            entity.Status = ConversationStatuses.Active;
            entity.JoinedAt = joinedAt;

            await db.SaveChangesAsync(ct);
            dto = entity.ToDto();
        }
        finally
        {
            stateLock.Release();
        }

        await publisher.PublishAsync(
            MessagingTopology.AgentJoinedRoutingKey,
            nameof(AgentJoinedEvent),
            dto.Id,
            new AgentJoinedEvent(dto.Id, agentId, agentName, joinedAt),
            ct);

        await hubContext.Clients.Group(ChatHub.GroupName(dto.Id))
            .SendAsync(ChatHubEvents.AgentJoined, dto, ct);

        await hubContext.Clients.All.SendAsync(ChatHubEvents.ConversationUpdated, dto, ct);

        return ServiceResult<ConversationDto>.Ok(dto);
    }

    public async Task<ServiceResult<MessageDto>> SendMessageAsync(
        Guid conversationId,
        SendMessageRequest request,
        CancellationToken ct = default)
    {
        var conversation = await db.Conversations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct);

        if (conversation is null)
        {
            return ServiceResult<MessageDto>.Fail(
                "CONVERSATION_NOT_FOUND",
                "Khong tim thay phien ho tro.",
                StatusCodes.Status404NotFound);
        }

        if (conversation.Status == ConversationStatuses.Closed)
        {
            return ServiceResult<MessageDto>.Fail(
                "CONVERSATION_CLOSED",
                "Khong the gui tin nhan vao phien da dong.",
                StatusCodes.Status400BadRequest);
        }

        if (string.IsNullOrWhiteSpace(request.SenderId) || string.IsNullOrWhiteSpace(request.Content))
        {
            return ServiceResult<MessageDto>.Fail(
                "INVALID_MESSAGE",
                "Thieu nguoi gui hoac noi dung tin nhan.",
                StatusCodes.Status400BadRequest);
        }

        var role = NormalizeRole(request.SenderRole);
        var senderId = request.SenderId.Trim();
        var senderName = string.IsNullOrWhiteSpace(request.SenderName)
            ? senderId
            : request.SenderName.Trim();
        var content = request.Content.Trim();

        if (senderId.Length > MaxIdLength || senderName.Length > MaxNameLength || content.Length > MaxContentLength)
        {
            return ServiceResult<MessageDto>.Fail(
                "INVALID_MESSAGE",
                $"Vuot qua do dai cho phep (SenderId <= {MaxIdLength}, SenderName <= {MaxNameLength}, Content <= {MaxContentLength}).",
                StatusCodes.Status400BadRequest);
        }

        var msg = new MessageDto(
            Id: Guid.NewGuid(),
            ConversationId: conversationId,
            SenderId: senderId,
            SenderName: senderName,
            SenderRole: role,
            Content: content,
            SentAt: DateTimeOffset.UtcNow);

        // 1. Realtime delivery via SignalR group (decoupled from DB write)
        await hubContext.Clients.Group(ChatHub.GroupName(conversationId))
            .SendAsync(ChatHubEvents.ReceiveMessage, msg, ct);

        // 2. Publish to RabbitMQ -> History Worker persists message & updates conversation stats
        await publisher.PublishAsync(
            MessagingTopology.MessageSentRoutingKey,
            nameof(MessageSentEvent),
            conversationId,
            new MessageSentEvent(msg.Id, msg.ConversationId, msg.SenderId, msg.SenderName, msg.SenderRole, msg.Content, msg.SentAt),
            ct);

        logger.LogInformation(
            "Dispatched realtime message {MessageId} in conversation {ConversationId} by {SenderRole}",
            msg.Id, conversationId, msg.SenderRole);

        return ServiceResult<MessageDto>.Ok(msg, StatusCodes.Status201Created);
    }

    public async Task<ServiceResult<ConversationDto>> CloseConversationAsync(
        Guid conversationId,
        string? closedBy = null,
        CancellationToken ct = default)
    {
        var stateLock = ConversationStateLocks.GetOrAdd(conversationId, _ => new SemaphoreSlim(1, 1));
        await stateLock.WaitAsync(ct);
        ConversationDto dto;
        DateTimeOffset closedAt;
        try
        {
            var entity = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct);
            if (entity is null)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "CONVERSATION_NOT_FOUND",
                    "Khong tim thay phien ho tro.",
                    StatusCodes.Status404NotFound);
            }

            if (entity.Status == ConversationStatuses.Closed)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "ALREADY_CLOSED",
                    "Phien ho tro nay da dong truoc do.",
                    StatusCodes.Status400BadRequest);
            }

            closedAt = DateTimeOffset.UtcNow;
            entity.Status = ConversationStatuses.Closed;
            entity.ClosedAt = closedAt;

            await db.SaveChangesAsync(ct);
            dto = entity.ToDto();
        }
        finally
        {
            stateLock.Release();
        }

        await publisher.PublishAsync(
            MessagingTopology.ConversationClosedRoutingKey,
            nameof(ConversationClosedEvent),
            dto.Id,
            new ConversationClosedEvent(dto.Id, closedBy, closedAt),
            ct);

        await hubContext.Clients.Group(ChatHub.GroupName(dto.Id))
            .SendAsync(ChatHubEvents.ConversationClosed, dto, ct);

        await hubContext.Clients.All.SendAsync(ChatHubEvents.ConversationUpdated, dto, ct);

        return ServiceResult<ConversationDto>.Ok(dto);
    }

    private static string NormalizeRole(string? role)
    {
        if (string.Equals(role?.Trim(), SenderRoles.Agent, StringComparison.OrdinalIgnoreCase))
            return SenderRoles.Agent;
        if (string.Equals(role?.Trim(), SenderRoles.System, StringComparison.OrdinalIgnoreCase))
            return SenderRoles.System;
        return SenderRoles.Customer;
    }
}
