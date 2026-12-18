using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace Chat.Tests.TestDoubles;

public sealed record SignalRInvocation(
    string Target,
    string Method,
    object?[] Arguments);

public sealed class FakeHubContext : IHubContext<ChatHub>
{
    private readonly FakeHubClients _clients = new();
    private readonly FakeGroupManager _groups = new();

    public List<SignalRInvocation> Invocations => _clients.Invocations;
    public List<(string Action, string ConnectionId, string GroupName)> GroupOperations => _groups.Operations;

    public IHubClients Clients => _clients;
    public IGroupManager Groups => _groups;

    public void Clear()
    {
        _clients.Invocations.Clear();
        _groups.Operations.Clear();
    }

    private sealed class FakeHubClients : IHubClients
    {
        public List<SignalRInvocation> Invocations { get; } = [];

        public IClientProxy All => new RecordingClientProxy("All", Invocations);
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) =>
            new RecordingClientProxy("AllExcept", Invocations);
        public IClientProxy Client(string connectionId) =>
            new RecordingClientProxy($"Client:{connectionId}", Invocations);
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) =>
            new RecordingClientProxy("Clients", Invocations);
        public IClientProxy Group(string groupName) =>
            new RecordingClientProxy($"Group:{groupName}", Invocations);
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
            new RecordingClientProxy($"GroupExcept:{groupName}", Invocations);
        public IClientProxy Groups(IReadOnlyList<string> groupNames) =>
            new RecordingClientProxy($"Groups:{string.Join(',', groupNames)}", Invocations);
        public IClientProxy User(string userId) =>
            new RecordingClientProxy($"User:{userId}", Invocations);
        public IClientProxy Users(IReadOnlyList<string> userIds) =>
            new RecordingClientProxy("Users", Invocations);
    }

    private sealed class RecordingClientProxy(string target, List<SignalRInvocation> invocations) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            invocations.Add(new SignalRInvocation(target, method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeGroupManager : IGroupManager
    {
        public List<(string Action, string ConnectionId, string GroupName)> Operations { get; } = [];

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Operations.Add(("Add", connectionId, groupName));
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Operations.Add(("Remove", connectionId, groupName));
            return Task.CompletedTask;
        }
    }
}
