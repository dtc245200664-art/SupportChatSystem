using System.Security.Claims;
using Chat.Api.Services;
using Chat.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public sealed class ChatHub(
    IChatService chatService,
    ILogger<ChatHub> logger,
    IPresenceTracker? presenceTracker = null) : Hub
{
    public static string GroupName(Guid conversationId) => $"conversation:{conversationId:N}";

    public override Task OnConnectedAsync()
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var role = Context.User.FindFirstValue(ClaimTypes.Role);
            if (string.Equals(role, UserRoles.Agent, StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
            {
                var agentKey = Context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? Context.User.FindFirstValue(ClaimTypes.Email)
                    ?? Context.ConnectionId;
                presenceTracker?.AgentConnected(Context.ConnectionId, agentKey);
            }
        }

        return base.OnConnectedAsync();
    }

    public async Task JoinConversationGroup(
        Guid conversationId,
        string participantId,
        string participantName,
        string role)
    {
        if (conversationId == Guid.Empty
            || string.IsNullOrWhiteSpace(participantId)
            || string.IsNullOrWhiteSpace(participantName)
            || string.IsNullOrWhiteSpace(role))
        {
            await Clients.Caller.SendAsync(
                ChatHubEvents.Error,
                new ApiError("INVALID_PARTICIPANT", "Thieu thong tin thanh vien khi tham gia nhom."),
                Context.ConnectionAborted);
            return;
        }

        var trimmedId = participantId.Trim();
        var trimmedName = participantName.Trim();
        var trimmedRole = role.Trim();
        if (trimmedId.Length > 100 || trimmedName.Length > 200 || trimmedRole.Length > 32)
        {
            await Clients.Caller.SendAsync(
                ChatHubEvents.Error,
                new ApiError("INVALID_PARTICIPANT", "Thong tin thanh vien vuot qua do dai cho phep."),
                Context.ConnectionAborted);
            return;
        }

        var conversation = await chatService.GetConversationByIdAsync(conversationId, Context.ConnectionAborted);
        if (conversation is null)
        {
            await Clients.Caller.SendAsync(
                ChatHubEvents.Error,
                new ApiError("CONVERSATION_NOT_FOUND", "Khong tim thay phien ho tro."),
                Context.ConnectionAborted);
            return;
        }

        var group = GroupName(conversationId);
        await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);

        if (string.Equals(trimmedRole, UserRoles.Agent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedRole, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            presenceTracker?.AgentConnected(Context.ConnectionId, trimmedId);
        }

        logger.LogInformation(
            "Connection {ConnectionId} ({Role}:{ParticipantId}) joined group {Group}",
            Context.ConnectionId, trimmedRole, trimmedId, group);

        await Clients.Group(group).SendAsync(
            ChatHubEvents.ParticipantJoinedGroup,
            new
            {
                conversationId,
                participantId = trimmedId,
                participantName = trimmedName,
                role = trimmedRole,
                joinedAt = DateTimeOffset.UtcNow
            },
            Context.ConnectionAborted);
    }

    public async Task LeaveConversationGroup(Guid conversationId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(conversationId), Context.ConnectionAborted);
    }

    public async Task AgentJoinConversation(Guid conversationId, string agentId, string agentName)
    {
        var result = await chatService.JoinConversationAsync(
            conversationId,
            new JoinConversationRequest(agentId, agentName),
            Context.ConnectionAborted);

        if (!result.IsSuccess)
        {
            await Clients.Caller.SendAsync(ChatHubEvents.Error, result.Error, Context.ConnectionAborted);
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(conversationId), Context.ConnectionAborted);
        presenceTracker?.AgentConnected(Context.ConnectionId, agentId);
    }

    public async Task SendMessage(
        Guid conversationId,
        string senderId,
        string senderName,
        string senderRole,
        string content)
    {
        var result = await chatService.SendMessageAsync(
            conversationId,
            new SendMessageRequest(senderId, senderName, senderRole, content),
            Context.ConnectionAborted);

        if (!result.IsSuccess)
        {
            await Clients.Caller.SendAsync(ChatHubEvents.Error, result.Error, Context.ConnectionAborted);
        }
    }

    public async Task CloseConversation(Guid conversationId, string? closedBy = null)
    {
        var result = await chatService.CloseConversationAsync(conversationId, closedBy, Context.ConnectionAborted);
        if (!result.IsSuccess)
        {
            await Clients.Caller.SendAsync(ChatHubEvents.Error, result.Error, Context.ConnectionAborted);
        }
    }

    public async Task SendTyping(
        Guid conversationId,
        string participantId,
        string participantName,
        string role,
        bool isTyping)
    {
        if (conversationId == Guid.Empty || string.IsNullOrWhiteSpace(participantId))
        {
            return;
        }

        var group = GroupName(conversationId);
        await Clients.OthersInGroup(group).SendAsync(
            ChatHubEvents.Typing,
            new
            {
                conversationId,
                participantId = participantId.Trim(),
                participantName = string.IsNullOrWhiteSpace(participantName) ? participantId.Trim() : participantName.Trim(),
                role = string.IsNullOrWhiteSpace(role) ? SenderRoles.Customer : role.Trim(),
                isTyping,
                timestamp = DateTimeOffset.UtcNow
            },
            Context.ConnectionAborted);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        presenceTracker?.ConnectionDisconnected(Context.ConnectionId);

        if (exception is not null)
        {
            logger.LogWarning(exception, "SignalR connection {ConnectionId} disconnected with error.", Context.ConnectionId);
        }
        else
        {
            logger.LogInformation("SignalR connection {ConnectionId} disconnected cleanly.", Context.ConnectionId);
        }

        return base.OnDisconnectedAsync(exception);
    }
}
