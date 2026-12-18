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
    Task<IReadOnlyList<ConversationDto>> GetConversationsForCustomerAsync(string? status, string? customerId, string? customerEmail, CancellationToken ct = default);
    Task<IReadOnlyList<ConversationDto>> SearchConversationsAsync(
        string? status = null,
        string? q = null,
        string? category = null,
        string? priority = null,
        string? customerId = null,
        string? customerEmail = null,
        string? agentId = null,
        string? agentEmail = null,
        CancellationToken ct = default);
    Task<ConversationDto?> GetConversationByIdAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesAsync(Guid conversationId, CancellationToken ct = default);
    Task<ConversationSummaryDto?> GetSummaryAsync(Guid conversationId, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<ConversationEventLogDto>>> GetEventLogsAsync(Guid conversationId, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<ConversationNoteDto>>> GetNotesAsync(Guid conversationId, CancellationToken ct = default);
    Task<ServiceResult<ConversationNoteDto>> AddNoteAsync(Guid conversationId, CreateConversationNoteRequest request, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> JoinConversationAsync(Guid conversationId, JoinConversationRequest request, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> TransferConversationAsync(Guid conversationId, TransferConversationRequest request, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> ReopenConversationAsync(Guid conversationId, string? reopenedBy = null, CancellationToken ct = default);
    Task<ServiceResult<ConversationExportDto>> GetExportDataAsync(Guid conversationId, CancellationToken ct = default);
    Task<ServiceResult<MessageDto>> SendMessageAsync(Guid conversationId, SendMessageRequest request, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> CloseConversationAsync(Guid conversationId, string? closedBy = null, CancellationToken ct = default);
    Task<ServiceResult<ConversationDto>> RateConversationAsync(Guid conversationId, RateConversationRequest request, CancellationToken ct = default);
    Task<OverviewStatsDto> GetOverviewStatsAsync(CancellationToken ct = default);
}

public sealed class ChatService(
    ChatDbContext db,
    IChatEventPublisher publisher,
    IHubContext<ChatHub> hubContext,
    ILogger<ChatService> logger,
    IPresenceTracker? presenceTracker = null) : IChatService
{
    private const int MaxIdLength = 100;
    private const int MaxNameLength = 200;
    private const int MaxSubjectLength = 300;
    private const int MaxCategoryLength = 100;
    private const int MaxPriorityLength = 32;
    private const int MaxContentLength = 4000;
    private const int MaxNoteContentLength = 2000;
    private const int MaxRatingCommentLength = 1000;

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
        var category = string.IsNullOrWhiteSpace(request.Category) ? TicketCategories.General : request.Category.Trim();
        var priority = NormalizePriority(request.Priority);

        if (customerId.Length > MaxIdLength
            || customerName.Length > MaxNameLength
            || (subject?.Length > MaxSubjectLength)
            || category.Length > MaxCategoryLength
            || priority.Length > MaxPriorityLength)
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
            Category = category,
            Priority = priority,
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

    public async Task<IReadOnlyList<ConversationDto>> GetConversationsForCustomerAsync(
        string? status,
        string? customerId,
        string? customerEmail,
        CancellationToken ct = default)
    {
        IQueryable<ConversationEntity> query = db.Conversations.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToLowerInvariant();
            query = query.Where(c => c.Status.ToLower() == normalized);
        }

        var idNorm = customerId?.Trim().ToLowerInvariant();
        var emailNorm = customerEmail?.Trim().ToLowerInvariant();

        if (!string.IsNullOrEmpty(idNorm) && !string.IsNullOrEmpty(emailNorm))
        {
            query = query.Where(c => c.CustomerId.ToLower() == idNorm || c.CustomerId.ToLower() == emailNorm);
        }
        else if (!string.IsNullOrEmpty(idNorm))
        {
            query = query.Where(c => c.CustomerId.ToLower() == idNorm);
        }
        else if (!string.IsNullOrEmpty(emailNorm))
        {
            query = query.Where(c => c.CustomerId.ToLower() == emailNorm);
        }

        var items = await query
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        return items.Select(c => c.ToDto()).ToList();
    }

    public async Task<IReadOnlyList<ConversationDto>> SearchConversationsAsync(
        string? status = null,
        string? q = null,
        string? category = null,
        string? priority = null,
        string? customerId = null,
        string? customerEmail = null,
        string? agentId = null,
        string? agentEmail = null,
        CancellationToken ct = default)
    {
        IQueryable<ConversationEntity> query = db.Conversations.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim().ToLowerInvariant();
            query = query.Where(c => c.Status.ToLower() == normalizedStatus);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var normalizedCategory = category.Trim().ToLowerInvariant();
            query = query.Where(c => c.Category.ToLower() == normalizedCategory);
        }

        if (!string.IsNullOrWhiteSpace(priority))
        {
            var normalizedPriority = priority.Trim().ToLowerInvariant();
            query = query.Where(c => c.Priority.ToLower() == normalizedPriority);
        }

        var custIdNorm = customerId?.Trim().ToLowerInvariant();
        var custEmailNorm = customerEmail?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(custIdNorm) && !string.IsNullOrEmpty(custEmailNorm))
        {
            query = query.Where(c => c.CustomerId.ToLower() == custIdNorm || c.CustomerId.ToLower() == custEmailNorm);
        }
        else if (!string.IsNullOrEmpty(custIdNorm))
        {
            query = query.Where(c => c.CustomerId.ToLower() == custIdNorm);
        }
        else if (!string.IsNullOrEmpty(custEmailNorm))
        {
            query = query.Where(c => c.CustomerId.ToLower() == custEmailNorm);
        }

        var agIdNorm = agentId?.Trim().ToLowerInvariant();
        var agEmailNorm = agentEmail?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(agIdNorm) && !string.IsNullOrEmpty(agEmailNorm))
        {
            query = query.Where(c => c.AgentId != null && (c.AgentId.ToLower() == agIdNorm || c.AgentId.ToLower() == agEmailNorm));
        }
        else if (!string.IsNullOrEmpty(agIdNorm))
        {
            query = query.Where(c => c.AgentId != null && c.AgentId.ToLower() == agIdNorm);
        }
        else if (!string.IsNullOrEmpty(agEmailNorm))
        {
            query = query.Where(c => c.AgentId != null && c.AgentId.ToLower() == agEmailNorm);
        }

        var items = await query
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var search = q.Trim();
            items = items.Where(c =>
                    c.CustomerName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || c.CustomerId.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (c.Subject is not null && c.Subject.Contains(search, StringComparison.OrdinalIgnoreCase))
                    || (c.AgentName is not null && c.AgentName.Contains(search, StringComparison.OrdinalIgnoreCase))
                    || c.Id.ToString().StartsWith(search, StringComparison.OrdinalIgnoreCase)
                    || c.Id.ToString("N").StartsWith(search, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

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

    public async Task<ServiceResult<IReadOnlyList<ConversationNoteDto>>> GetNotesAsync(
        Guid conversationId,
        CancellationToken ct = default)
    {
        var exists = await db.Conversations.AsNoTracking().AnyAsync(c => c.Id == conversationId, ct);
        if (!exists)
        {
            return ServiceResult<IReadOnlyList<ConversationNoteDto>>.Fail(
                "CONVERSATION_NOT_FOUND",
                "Khong tim thay phien ho tro.",
                StatusCodes.Status404NotFound);
        }

        var notes = await db.ConversationNotes.AsNoTracking()
            .Where(n => n.ConversationId == conversationId)
            .OrderBy(n => n.CreatedAt)
            .ToListAsync(ct);

        return ServiceResult<IReadOnlyList<ConversationNoteDto>>.Ok(notes.Select(n => n.ToDto()).ToList());
    }

    public async Task<ServiceResult<ConversationNoteDto>> AddNoteAsync(
        Guid conversationId,
        CreateConversationNoteRequest request,
        CancellationToken ct = default)
    {
        var exists = await db.Conversations.AsNoTracking().AnyAsync(c => c.Id == conversationId, ct);
        if (!exists)
        {
            return ServiceResult<ConversationNoteDto>.Fail(
                "CONVERSATION_NOT_FOUND",
                "Khong tim thay phien ho tro.",
                StatusCodes.Status404NotFound);
        }

        if (string.IsNullOrWhiteSpace(request.Content))
        {
            return ServiceResult<ConversationNoteDto>.Fail(
                "INVALID_NOTE",
                "Noi dung ghi chu khong duoc de trong.",
                StatusCodes.Status400BadRequest);
        }

        var content = request.Content.Trim();
        if (content.Length > MaxNoteContentLength)
        {
            return ServiceResult<ConversationNoteDto>.Fail(
                "INVALID_NOTE",
                $"Noi dung ghi chu khong duoc vuot qua {MaxNoteContentLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        var authorId = string.IsNullOrWhiteSpace(request.AuthorId) ? "agent" : request.AuthorId.Trim();
        var authorName = string.IsNullOrWhiteSpace(request.AuthorName) ? authorId : request.AuthorName.Trim();
        var authorRole = string.IsNullOrWhiteSpace(request.AuthorRole) ? UserRoles.Agent : request.AuthorRole.Trim();

        if (authorId.Length > MaxIdLength || authorName.Length > MaxNameLength || authorRole.Length > 32)
        {
            return ServiceResult<ConversationNoteDto>.Fail(
                "INVALID_NOTE",
                $"Thong tin tac gia vuot qua do dai cho phep (AuthorId <= {MaxIdLength}, AuthorName <= {MaxNameLength}).",
                StatusCodes.Status400BadRequest);
        }

        var entity = new ConversationNoteEntity
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            AuthorId = authorId,
            AuthorName = authorName,
            AuthorRole = authorRole,
            Content = content,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.ConversationNotes.Add(entity);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Added internal note {NoteId} on conversation {ConversationId} by {AuthorName}.",
            entity.Id, conversationId, entity.AuthorName);

        return ServiceResult<ConversationNoteDto>.Ok(entity.ToDto(), StatusCodes.Status201Created);
    }

    public async Task<ServiceResult<ConversationDto>> TransferConversationAsync(
        Guid conversationId,
        TransferConversationRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.TargetAgentId) || string.IsNullOrWhiteSpace(request.TargetAgentName))
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_AGENT",
                "Thieu thong tin nhan vien duoc chuyen tiep.",
                StatusCodes.Status400BadRequest);
        }

        var targetAgentId = request.TargetAgentId.Trim();
        var targetAgentName = request.TargetAgentName.Trim();
        var transferredBy = string.IsNullOrWhiteSpace(request.TransferredBy) ? null : request.TransferredBy.Trim();

        if (targetAgentId.Length > MaxIdLength || targetAgentName.Length > MaxNameLength)
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_AGENT",
                $"Vuot qua do dai cho phep (TargetAgentId <= {MaxIdLength}, TargetAgentName <= {MaxNameLength}).",
                StatusCodes.Status400BadRequest);
        }

        var stateLock = ConversationStateLocks.GetOrAdd(conversationId, _ => new SemaphoreSlim(1, 1));
        await stateLock.WaitAsync(ct);
        ConversationDto dto;
        string? fromAgentId;
        string? fromAgentName;
        DateTimeOffset transferredAt;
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

            if (entity.Status != ConversationStatuses.Active)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "INVALID_STATE",
                    "Chi co the chuyen tiep phien dang o trang thai Active.",
                    StatusCodes.Status400BadRequest);
            }

            fromAgentId = entity.AgentId;
            fromAgentName = entity.AgentName;
            transferredAt = DateTimeOffset.UtcNow;

            entity.AgentId = targetAgentId;
            entity.AgentName = targetAgentName;

            await db.SaveChangesAsync(ct);
            dto = entity.ToDto();
        }
        finally
        {
            stateLock.Release();
        }

        await publisher.PublishAsync(
            MessagingTopology.ConversationTransferredRoutingKey,
            nameof(ConversationTransferredEvent),
            dto.Id,
            new ConversationTransferredEvent(
                dto.Id,
                fromAgentId,
                fromAgentName,
                targetAgentId,
                targetAgentName,
                transferredBy,
                transferredAt),
            ct);

        await hubContext.Clients.Group(ChatHub.GroupName(dto.Id))
            .SendAsync(ChatHubEvents.AgentJoined, dto, ct);

        await hubContext.Clients.All.SendAsync(ChatHubEvents.ConversationUpdated, dto, ct);

        logger.LogInformation("Transferred conversation {ConversationId} from {FromAgent} to {TargetAgent}.",
            dto.Id, fromAgentName ?? "unassigned", targetAgentName);

        return ServiceResult<ConversationDto>.Ok(dto);
    }

    public async Task<ServiceResult<ConversationDto>> ReopenConversationAsync(
        Guid conversationId,
        string? reopenedBy = null,
        CancellationToken ct = default)
    {
        var stateLock = ConversationStateLocks.GetOrAdd(conversationId, _ => new SemaphoreSlim(1, 1));
        await stateLock.WaitAsync(ct);
        ConversationDto dto;
        DateTimeOffset reopenedAt;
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

            if (entity.Status != ConversationStatuses.Closed)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "INVALID_STATE",
                    "Chi co the mo lai phien dang o trang thai Closed.",
                    StatusCodes.Status400BadRequest);
            }

            reopenedAt = DateTimeOffset.UtcNow;
            entity.Status = ConversationStatuses.Active;
            entity.ClosedAt = null;

            await db.SaveChangesAsync(ct);
            dto = entity.ToDto();
        }
        finally
        {
            stateLock.Release();
        }

        await publisher.PublishAsync(
            MessagingTopology.ConversationReopenedRoutingKey,
            nameof(ConversationReopenedEvent),
            dto.Id,
            new ConversationReopenedEvent(dto.Id, string.IsNullOrWhiteSpace(reopenedBy) ? null : reopenedBy.Trim(), reopenedAt),
            ct);

        await hubContext.Clients.All.SendAsync(ChatHubEvents.ConversationUpdated, dto, ct);

        logger.LogInformation("Reopened conversation {ConversationId} by {ReopenedBy}.",
            dto.Id, reopenedBy ?? "unknown");

        return ServiceResult<ConversationDto>.Ok(dto);
    }

    public async Task<ServiceResult<ConversationExportDto>> GetExportDataAsync(
        Guid conversationId,
        CancellationToken ct = default)
    {
        var entity = await db.Conversations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct);

        if (entity is null)
        {
            return ServiceResult<ConversationExportDto>.Fail(
                "CONVERSATION_NOT_FOUND",
                "Khong tim thay phien ho tro.",
                StatusCodes.Status404NotFound);
        }

        var messages = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.SentAt)
            .ToListAsync(ct);

        var export = new ConversationExportDto(
            Conversation: entity.ToDto(),
            Summary: entity.ToSummaryDto(),
            Messages: messages.Select(m => m.ToDto()).ToList());

        return ServiceResult<ConversationExportDto>.Ok(export);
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

    public async Task<ServiceResult<ConversationDto>> RateConversationAsync(
        Guid conversationId,
        RateConversationRequest request,
        CancellationToken ct = default)
    {
        if (request.Rating < 1 || request.Rating > 5)
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_RATING",
                "Diem danh gia phai nam trong khoang tu 1 den 5.",
                StatusCodes.Status400BadRequest);
        }

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment?.Length > MaxRatingCommentLength)
        {
            return ServiceResult<ConversationDto>.Fail(
                "INVALID_RATING",
                $"Nhan xet khong duoc vuot qua {MaxRatingCommentLength} ky tu.",
                StatusCodes.Status400BadRequest);
        }

        var stateLock = ConversationStateLocks.GetOrAdd(conversationId, _ => new SemaphoreSlim(1, 1));
        await stateLock.WaitAsync(ct);
        ConversationDto dto;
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

            if (entity.Status != ConversationStatuses.Closed)
            {
                return ServiceResult<ConversationDto>.Fail(
                    "CONVERSATION_NOT_CLOSED",
                    "Chi co the danh gia phien ho tro da dong.",
                    StatusCodes.Status400BadRequest);
            }

            entity.Rating = request.Rating;
            entity.RatingComment = comment;

            await db.SaveChangesAsync(ct);
            dto = entity.ToDto();
        }
        finally
        {
            stateLock.Release();
        }

        await hubContext.Clients.All.SendAsync(ChatHubEvents.ConversationUpdated, dto, ct);

        return ServiceResult<ConversationDto>.Ok(dto);
    }

    public async Task<OverviewStatsDto> GetOverviewStatsAsync(CancellationToken ct = default)
    {
        var conversations = await db.Conversations.AsNoTracking()
            .Select(c => new
            {
                c.Status,
                c.MessageCount,
                c.CreatedAt,
                c.FirstAgentReplyAt,
                c.Rating
            })
            .ToListAsync(ct);

        var persistedMessagesCount = await db.Messages.AsNoTracking().CountAsync(ct);
        var conversationMessageSum = conversations.Sum(c => c.MessageCount);

        var firstResponseDurations = conversations
            .Where(c => c.FirstAgentReplyAt.HasValue)
            .Select(c => (c.FirstAgentReplyAt!.Value - c.CreatedAt).TotalSeconds)
            .ToList();

        double? avgFirstResponse = firstResponseDurations.Count > 0
            ? Math.Round(firstResponseDurations.Average(), 2)
            : null;

        var ratings = conversations
            .Where(c => c.Rating.HasValue)
            .Select(c => (double)c.Rating!.Value)
            .ToList();

        double? avgRating = ratings.Count > 0
            ? Math.Round(ratings.Average(), 2)
            : null;

        return new OverviewStatsDto(
            TotalConversations: conversations.Count,
            WaitingCount: conversations.Count(c => c.Status == ConversationStatuses.Waiting),
            ActiveCount: conversations.Count(c => c.Status == ConversationStatuses.Active),
            ClosedCount: conversations.Count(c => c.Status == ConversationStatuses.Closed),
            TotalMessages: Math.Max(conversationMessageSum, persistedMessagesCount),
            AverageFirstResponseSeconds: avgFirstResponse,
            AverageRating: avgRating,
            OnlineAgents: presenceTracker?.GetOnlineAgentCount() ?? 0);
    }

    private static string NormalizePriority(string? priority)
    {
        if (string.IsNullOrWhiteSpace(priority))
            return TicketPriorities.Normal;

        return priority.Trim().ToLowerInvariant() switch
        {
            "low" => TicketPriorities.Low,
            "normal" => TicketPriorities.Normal,
            "high" => TicketPriorities.High,
            "urgent" => TicketPriorities.Urgent,
            _ => priority.Trim()
        };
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
