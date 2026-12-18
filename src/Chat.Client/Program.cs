using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

var apiBaseUrl = args.Length > 0 ? args[0].TrimEnd('/') : "http://localhost:5050";
using var http = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };

Console.WriteLine($"SupportChatSystem E2E Client -> {apiBaseUrl}");

// 1. Tao phien ho tro moi (Waiting)
Console.WriteLine("\n[1] POST /conversations - Tao phien ho tro moi");
var createRes = await http.PostAsJsonAsync("/conversations",
    new CreateConversationRequest("CUS01", "Nguyen Van A", "Kiem tra don hang #DH-2026"));

if (createRes.StatusCode != HttpStatusCode.Created)
{
    await PrintApiErrorAsync(createRes);
    return 1;
}

var conv = await createRes.Content.ReadFromJsonAsync<ConversationDto>()
    ?? throw new InvalidOperationException("Khong doc duoc ConversationDto.");
Console.WriteLine($"    Created: {conv.Id} | Status: {conv.Status}");

// 2. Ket noi SignalR Hub cho Customer va Agent
Console.WriteLine("\n[2] SignalR Hub - Ket noi Customer & Agent vao cung nhom phien");
await using var customerHub = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl}/hubs/chat")
    .WithAutomaticReconnect()
    .Build();

await using var agentHub = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl}/hubs/chat")
    .WithAutomaticReconnect()
    .Build();

customerHub.On<MessageDto>(ChatHubEvents.ReceiveMessage, msg =>
    Console.WriteLine($"    [Customer received realtime] {msg.SenderRole} ({msg.SenderName}): {msg.Content}"));

agentHub.On<MessageDto>(ChatHubEvents.ReceiveMessage, msg =>
    Console.WriteLine($"    [Agent received realtime]    {msg.SenderRole} ({msg.SenderName}): {msg.Content}"));

customerHub.On<ConversationDto>(ChatHubEvents.AgentJoined, c =>
    Console.WriteLine($"    [Customer notified] Agent joined: {c.AgentName} | Status: {c.Status}"));

customerHub.On<ConversationDto>(ChatHubEvents.ConversationClosed, c =>
    Console.WriteLine($"    [Customer notified] Conversation closed at {c.ClosedAt:HH:mm:ss}"));

await customerHub.StartAsync();
await agentHub.StartAsync();

await customerHub.InvokeAsync("JoinConversationGroup", conv.Id, "CUS01", "Nguyen Van A", SenderRoles.Customer);
await agentHub.InvokeAsync("AgentJoinConversation", conv.Id, "AGT01", "Tu van vien Lan");

// 3. Trao doi tin nhan realtime qua SignalR -> RabbitMQ -> HistoryWorker
Console.WriteLine("\n[3] SignalR SendMessage - Trao doi tin nhan realtime");
await customerHub.InvokeAsync("SendMessage", conv.Id, "CUS01", "Nguyen Van A", SenderRoles.Customer,
    "Chao shop, don hang #DH-2026 cua toi den dau roi?");
await Task.Delay(300);
await agentHub.InvokeAsync("SendMessage", conv.Id, "AGT01", "Tu van vien Lan", SenderRoles.Agent,
    "Chao anh, don hang dang duoc giao trong hom nay nhe!");
await Task.Delay(300);
await customerHub.InvokeAsync("SendMessage", conv.Id, "CUS01", "Nguyen Van A", SenderRoles.Customer,
    "Cam on shop nhieu!");

// 4. Dong phien ho tro (Active -> Closed)
Console.WriteLine("\n[4] POST /conversations/{id}/close - Dong phien ho tro");
var closeRes = await http.PostAsync($"/conversations/{conv.Id}/close?closedBy=AGT01", null);
if (closeRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(closeRes);
    return 1;
}
var closedConv = await closeRes.Content.ReadFromJsonAsync<ConversationDto>();
Console.WriteLine($"    Closed: {closedConv?.Id} | Status: {closedConv?.Status}");

// Cho HistoryWorker xu ly xong cac event tu RabbitMQ
Console.WriteLine("\n[5] Cho HistoryWorker luu lich su tu RabbitMQ -> PostgreSQL...");
await Task.Delay(1500);

var history = await http.GetFromJsonAsync<List<MessageDto>>($"/conversations/{conv.Id}/messages") ?? [];
Console.WriteLine($"    Persisted messages ({history.Count}):");
foreach (var m in history)
{
    Console.WriteLine($"    - [{m.SentAt:HH:mm:ss}] ({m.SenderRole}) {m.SenderName}: {m.Content}");
}
if (history.Count != 3)
{
    Console.Error.WriteLine($"    ERROR: Expected 3 persisted messages, got {history.Count}.");
    return 1;
}

var summary = await http.GetFromJsonAsync<ConversationSummaryDto>($"/conversations/{conv.Id}/summary");
Console.WriteLine($"    Summary: Total={summary?.TotalMessages}, Customer={summary?.CustomerMessages}, Agent={summary?.AgentMessages}, FirstReply={summary?.FirstResponseSeconds}s");
if (summary is null || summary.TotalMessages != 3 || summary.CustomerMessages != 2 || summary.AgentMessages != 1)
{
    Console.Error.WriteLine("    ERROR: Summary counters do not match expected values (3 total, 2 customer, 1 agent).");
    return 1;
}

// 6. Kiem tra gui tin nhan vao phien da dong -> 400 BadRequest
Console.WriteLine("\n[6] Kiem tra gui tin nhan vao phien da dong (expected 400)");
var invalidRes = await http.PostAsJsonAsync($"/conversations/{conv.Id}/messages",
    new SendMessageRequest("CUS01", "Nguyen Van A", SenderRoles.Customer, "Alo con ai khong?"));
Console.WriteLine($"    HTTP {(int)invalidRes.StatusCode} {invalidRes.StatusCode}");
await PrintApiErrorAsync(invalidRes);
if (invalidRes.StatusCode != HttpStatusCode.BadRequest)
{
    Console.Error.WriteLine($"    ERROR: Expected 400 BadRequest for closed conversation, got {(int)invalidRes.StatusCode}.");
    return 1;
}

return 0;

static async Task PrintApiErrorAsync(HttpResponseMessage response)
{
    var body = await response.Content.ReadAsStringAsync();
    if (string.IsNullOrWhiteSpace(body))
    {
        Console.WriteLine($"    Error HTTP {(int)response.StatusCode}: (empty body)");
        return;
    }

    try
    {
        var error = JsonSerializer.Deserialize<ApiError>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (error is not null && (!string.IsNullOrWhiteSpace(error.Code) || !string.IsNullOrWhiteSpace(error.Message)))
        {
            Console.WriteLine($"    Error [{error.Code}]: {error.Message}");
            return;
        }
    }
    catch (JsonException)
    {
        // Fall back to raw response body
    }

    Console.WriteLine($"    Error HTTP {(int)response.StatusCode}: {body}");
}
