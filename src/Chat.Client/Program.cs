using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

var apiBaseUrl = args.Length > 0 ? args[0].TrimEnd('/') : "http://localhost:5050";
var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

using var customerHttp = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };
using var agentHttp = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };

Console.WriteLine($"SupportChatSystem Enterprise E2E Client -> {apiBaseUrl}");

// 0. Dang nhap JWT cho Customer va Agent
Console.WriteLine("\n[0] POST /auth/login - Dang nhap Customer & Agent");
var customerLoginRes = await customerHttp.PostAsJsonAsync("/auth/login",
    new LoginRequest("khachhang@gmail.com", "Customer@123"));
if (customerLoginRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(customerLoginRes);
    return 1;
}
var customerAuth = await customerLoginRes.Content.ReadFromJsonAsync<AuthResponse>(jsonOptions)
    ?? throw new InvalidOperationException("Khong doc duoc AuthResponse cho Customer.");
customerHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerAuth.AccessToken);
Console.WriteLine($"    Customer logged in: {customerAuth.User.FullName} ({customerAuth.User.Email}, Role={customerAuth.User.Role})");

var agentLoginRes = await agentHttp.PostAsJsonAsync("/auth/login",
    new LoginRequest("lan.agent@support.vn", "Agent@123"));
if (agentLoginRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(agentLoginRes);
    return 1;
}
var agentAuth = await agentLoginRes.Content.ReadFromJsonAsync<AuthResponse>(jsonOptions)
    ?? throw new InvalidOperationException("Khong doc duoc AuthResponse cho Agent.");
agentHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", agentAuth.AccessToken);
Console.WriteLine($"    Agent logged in:    {agentAuth.User.FullName} ({agentAuth.User.Email}, Role={agentAuth.User.Role}, Dept={agentAuth.User.Department})");

// Verify /auth/me
var meRes = await customerHttp.GetAsync("/auth/me");
if (meRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(meRes);
    return 1;
}
var me = await meRes.Content.ReadFromJsonAsync<UserDto>(jsonOptions);
Console.WriteLine($"    Verified GET /auth/me: {me?.Email} ({me?.Role})");

// 1. Tao phien ho tro moi (Waiting) voi Category & Priority
Console.WriteLine("\n[1] POST /conversations - Tao phien ho tro moi");
var createRes = await customerHttp.PostAsJsonAsync("/conversations",
    new CreateConversationRequest(
        customerAuth.User.Id.ToString(),
        customerAuth.User.FullName,
        "Kiem tra don hang #DH-2026",
        TicketCategories.OrdersAndBilling,
        TicketPriorities.High));

if (createRes.StatusCode != HttpStatusCode.Created)
{
    await PrintApiErrorAsync(createRes);
    return 1;
}

var conv = await createRes.Content.ReadFromJsonAsync<ConversationDto>(jsonOptions)
    ?? throw new InvalidOperationException("Khong doc duoc ConversationDto.");
Console.WriteLine($"    Created: {conv.Id} | Status: {conv.Status} | Category: {conv.Category} | Priority: {conv.Priority}");

// 2. Ket noi SignalR Hub cho Customer va Agent voi JWT AccessTokenProvider
Console.WriteLine("\n[2] SignalR Hub - Ket noi Customer & Agent voi JWT AccessTokenProvider");
await using var customerHub = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl}/hubs/chat", options =>
    {
        options.AccessTokenProvider = () => Task.FromResult<string?>(customerAuth.AccessToken);
    })
    .WithAutomaticReconnect()
    .Build();

await using var agentHub = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl}/hubs/chat", options =>
    {
        options.AccessTokenProvider = () => Task.FromResult<string?>(agentAuth.AccessToken);
    })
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

await customerHub.InvokeAsync("JoinConversationGroup", conv.Id, customerAuth.User.Id.ToString(), customerAuth.User.FullName, SenderRoles.Customer);
await agentHub.InvokeAsync("AgentJoinConversation", conv.Id, agentAuth.User.Id.ToString(), agentAuth.User.FullName);

// 3. Trao doi tin nhan realtime qua SignalR -> RabbitMQ -> HistoryWorker
Console.WriteLine("\n[3] SignalR SendMessage - Trao doi tin nhan realtime");
await customerHub.InvokeAsync("SendMessage", conv.Id, customerAuth.User.Id.ToString(), customerAuth.User.FullName, SenderRoles.Customer,
    "Chao shop, don hang #DH-2026 cua toi den dau roi?");
await Task.Delay(300);
await agentHub.InvokeAsync("SendMessage", conv.Id, agentAuth.User.Id.ToString(), agentAuth.User.FullName, SenderRoles.Agent,
    "Chao anh, don hang dang duoc giao trong hom nay nhe!");
await Task.Delay(300);
await customerHub.InvokeAsync("SendMessage", conv.Id, customerAuth.User.Id.ToString(), customerAuth.User.FullName, SenderRoles.Customer,
    "Cam on shop nhieu!");

// 4. Dong phien ho tro (Active -> Closed)
Console.WriteLine("\n[4] POST /conversations/{id}/close - Dong phien ho tro");
var closeRes = await agentHttp.PostAsync($"/conversations/{conv.Id}/close?closedBy={Uri.EscapeDataString(agentAuth.User.Email)}", null);
if (closeRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(closeRes);
    return 1;
}
var closedConv = await closeRes.Content.ReadFromJsonAsync<ConversationDto>(jsonOptions);
Console.WriteLine($"    Closed: {closedConv?.Id} | Status: {closedConv?.Status}");

// 5. Cho HistoryWorker xu ly xong cac event tu RabbitMQ
Console.WriteLine("\n[5] Cho HistoryWorker luu lich su tu RabbitMQ -> PostgreSQL...");
await Task.Delay(1500);

var history = await customerHttp.GetFromJsonAsync<List<MessageDto>>($"/conversations/{conv.Id}/messages", jsonOptions) ?? [];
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

var summary = await customerHttp.GetFromJsonAsync<ConversationSummaryDto>($"/conversations/{conv.Id}/summary", jsonOptions);
Console.WriteLine($"    Summary: Total={summary?.TotalMessages}, Customer={summary?.CustomerMessages}, Agent={summary?.AgentMessages}, FirstReply={summary?.FirstResponseSeconds}s");
if (summary is null || summary.TotalMessages != 3 || summary.CustomerMessages != 2 || summary.AgentMessages != 1)
{
    Console.Error.WriteLine("    ERROR: Summary counters do not match expected values (3 total, 2 customer, 1 agent).");
    return 1;
}

// 6. Kiem tra gui tin nhan vao phien da dong -> 400 BadRequest
Console.WriteLine("\n[6] Kiem tra gui tin nhan vao phien da dong (expected 400)");
var invalidRes = await customerHttp.PostAsJsonAsync($"/conversations/{conv.Id}/messages",
    new SendMessageRequest(customerAuth.User.Id.ToString(), customerAuth.User.FullName, SenderRoles.Customer, "Alo con ai khong?"));
Console.WriteLine($"    HTTP {(int)invalidRes.StatusCode} {invalidRes.StatusCode}");
await PrintApiErrorAsync(invalidRes);
if (invalidRes.StatusCode != HttpStatusCode.BadRequest)
{
    Console.Error.WriteLine($"    ERROR: Expected 400 BadRequest for closed conversation, got {(int)invalidRes.StatusCode}.");
    return 1;
}

// 7. Danh gia chat luong ho tro (CSAT)
Console.WriteLine("\n[7] POST /conversations/{id}/rate - Danh gia CSAT 5 sao");
var rateRes = await customerHttp.PostAsJsonAsync($"/conversations/{conv.Id}/rate",
    new RateConversationRequest(5, "Tu van nhanh chong, nhiet tinh!"));
if (rateRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(rateRes);
    return 1;
}
var ratedConv = await rateRes.Content.ReadFromJsonAsync<ConversationDto>(jsonOptions);
Console.WriteLine($"    Rated: {ratedConv?.Rating}/5 | Comment: {ratedConv?.RatingComment}");
if (ratedConv?.Rating != 5)
{
    Console.Error.WriteLine("    ERROR: Expected Rating=5 after CSAT submission.");
    return 1;
}

// 8. Kiem tra GET /stats/overview & GET /conversations?mine=true
Console.WriteLine("\n[8] GET /stats/overview & GET /conversations?mine=true");
var overview = await agentHttp.GetFromJsonAsync<OverviewStatsDto>("/stats/overview", jsonOptions);
Console.WriteLine($"    Overview: Total={overview?.TotalConversations}, Waiting={overview?.WaitingCount}, Active={overview?.ActiveCount}, Closed={overview?.ClosedCount}, Messages={overview?.TotalMessages}, AvgRating={overview?.AverageRating}, OnlineAgents={overview?.OnlineAgents}");
if (overview is null || overview.TotalConversations < 1 || overview.ClosedCount < 1)
{
    Console.Error.WriteLine("    ERROR: Overview stats did not reflect the completed conversation.");
    return 1;
}

var myConvs = await customerHttp.GetFromJsonAsync<List<ConversationDto>>("/conversations?mine=true", jsonOptions) ?? [];
Console.WriteLine($"    Customer's conversations (?mine=true): {myConvs.Count}");
if (!myConvs.Any(c => c.Id == conv.Id))
{
    Console.Error.WriteLine("    ERROR: Expected customer's conversation in GET /conversations?mine=true.");
    return 1;
}

// 9. Kiem tra Internal Agent Notes (POST/GET /conversations/{id}/notes)
Console.WriteLine("\n[9] POST /conversations/{id}/notes - Them ghi chu noi bo cho Agent");
var noteRes = await agentHttp.PostAsJsonAsync($"/conversations/{conv.Id}/notes",
    new CreateConversationNoteRequest("Da kiem tra ma don #DH-2026 voi bo phan van chuyen."));
if (noteRes.StatusCode != HttpStatusCode.Created)
{
    await PrintApiErrorAsync(noteRes);
    return 1;
}
var createdNote = await noteRes.Content.ReadFromJsonAsync<ConversationNoteDto>(jsonOptions);
Console.WriteLine($"    Created Note: {createdNote?.Id} by {createdNote?.AuthorName} ({createdNote?.AuthorRole})");

// 10. Kiem tra Transcript Export (GET /conversations/{id}/export?format=txt)
Console.WriteLine("\n[10] GET /conversations/{id}/export?format=txt - Xuat bien ban hoi thoai");
var exportRes = await agentHttp.GetAsync($"/conversations/{conv.Id}/export?format=txt");
if (exportRes.StatusCode != HttpStatusCode.OK)
{
    await PrintApiErrorAsync(exportRes);
    return 1;
}
var transcriptText = await exportRes.Content.ReadAsStringAsync();
Console.WriteLine($"    Exported transcript length: {transcriptText.Length} chars (Content-Type: {exportRes.Content.Headers.ContentType})");
if (!transcriptText.Contains("DH-2026", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("    ERROR: Exported transcript missing expected conversation subject/content.");
    return 1;
}

// 11. Kiem tra Search/Filter (GET /conversations?q=DH-2026)
Console.WriteLine("\n[11] GET /conversations?q=DH-2026 - Tim kiem phien ho tro");
var searchResults = await agentHttp.GetFromJsonAsync<List<ConversationDto>>("/conversations?q=DH-2026", jsonOptions) ?? [];
Console.WriteLine($"    Search matches for 'DH-2026': {searchResults.Count}");
if (!searchResults.Any(c => c.Id == conv.Id))
{
    Console.Error.WriteLine("    ERROR: Expected conversation in GET /conversations?q=DH-2026.");
    return 1;
}

Console.WriteLine("\nAll E2E enterprise checks passed!");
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
