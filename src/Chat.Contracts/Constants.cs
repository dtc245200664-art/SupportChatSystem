namespace Chat.Contracts;

public static class ConversationStatuses
{
    public const string Waiting = "Waiting";
    public const string Active = "Active";
    public const string Closed = "Closed";
}

public static class SenderRoles
{
    public const string Customer = "Customer";
    public const string Agent = "Agent";
    public const string System = "System";
}

public static class MessagingTopology
{
    public const string ExchangeName = "support.chat.events";
    public const string DeadLetterExchangeName = "support.chat.dlx";
    public const string HistoryQueueName = "support.chat.history.queue";
    public const string HistoryDeadLetterQueueName = "support.chat.history.dlq";

    public const string ConversationCreatedRoutingKey = "conversation.created";
    public const string AgentJoinedRoutingKey = "conversation.agent.joined";
    public const string MessageSentRoutingKey = "conversation.message.sent";
    public const string ConversationClosedRoutingKey = "conversation.closed";
}

public static class ChatHubEvents
{
    public const string ReceiveMessage = "ReceiveMessage";
    public const string AgentJoined = "AgentJoined";
    public const string ConversationClosed = "ConversationClosed";
    public const string ParticipantJoinedGroup = "ParticipantJoinedGroup";
    public const string ConversationUpdated = "ConversationUpdated";
    public const string Typing = "Typing";
    public const string Error = "Error";
}
