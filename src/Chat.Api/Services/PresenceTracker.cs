using System.Collections.Concurrent;

namespace Chat.Api.Services;

public interface IPresenceTracker
{
    void AgentConnected(string connectionId, string agentKey);
    void ConnectionDisconnected(string connectionId);
    int GetOnlineAgentCount();
}

public sealed class PresenceTracker : IPresenceTracker
{
    private readonly ConcurrentDictionary<string, string> _connectionToAgent = new(StringComparer.Ordinal);

    public void AgentConnected(string connectionId, string agentKey)
    {
        if (string.IsNullOrWhiteSpace(connectionId) || string.IsNullOrWhiteSpace(agentKey))
        {
            return;
        }

        _connectionToAgent[connectionId] = agentKey.Trim().ToLowerInvariant();
    }

    public void ConnectionDisconnected(string connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        _connectionToAgent.TryRemove(connectionId, out _);
    }

    public int GetOnlineAgentCount()
    {
        return _connectionToAgent.Values
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
    }
}
