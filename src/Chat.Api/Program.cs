using Chat.Api.Hubs;
using Chat.Api.Messaging;
using Chat.Api.Services;
using Chat.Contracts;
using Chat.Infrastructure.Messaging;
using Chat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ChatDb")
    ?? throw new InvalidOperationException("ConnectionStrings:ChatDb is required.");

builder.Services.AddDbContext<ChatDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IChatEventPublisher, RabbitMqEventPublisher>();
builder.Services.AddScoped<IChatService, ChatService>();
builder.Services.AddSignalR();

builder.Services.AddCors(opt =>
{
    opt.AddDefaultPolicy(policy =>
        policy.AllowAnyHeader()
              .AllowAnyMethod()
              .SetIsOriginAllowed(_ => true)
              .AllowCredentials());
});

var app = builder.Build();

await EnsureDatabaseReadyAsync(app.Services, app.Logger);

app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();

// Health check
app.MapGet("/health", () => Results.Ok(new
{
    service = "Chat.Api",
    status = "healthy",
    timestamp = DateTimeOffset.UtcNow
}));

// 1. POST /conversations - Tao phien ho tro moi (Waiting)
app.MapPost("/conversations", async (CreateConversationRequest request, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.CreateConversationAsync(request, ct);
    return result.IsSuccess
        ? Results.Created($"/conversations/{result.Value!.Id}", result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 2. GET /conversations - Lay danh sach phien (?status=Waiting|Active|Closed)
app.MapGet("/conversations", async (string? status, IChatService chatService, CancellationToken ct) =>
{
    var list = await chatService.GetConversationsAsync(status, ct);
    return Results.Ok(list);
});

// 3. GET /conversations/{id} - Tra cuu chi tiet phien
app.MapGet("/conversations/{id:guid}", async (Guid id, IChatService chatService, CancellationToken ct) =>
{
    var conversation = await chatService.GetConversationByIdAsync(id, ct);
    return conversation is null
        ? Results.NotFound(new ApiError("CONVERSATION_NOT_FOUND", "Khong tim thay phien ho tro."))
        : Results.Ok(conversation);
});

// 4. GET /conversations/{id}/messages - Tra cuu lich su tin nhan (da duoc History Worker luu DB)
app.MapGet("/conversations/{id:guid}/messages", async (Guid id, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.GetMessagesAsync(id, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 5. POST /conversations/{id}/close - Dong phien ho tro (Closed) + RabbitMQ + SignalR
app.MapPost("/conversations/{id:guid}/close", async (Guid id, string? closedBy, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.CloseConversationAsync(id, closedBy, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 6. POST /conversations/{id}/join - Nhan vien tham gia phien (Waiting -> Active)
app.MapPost("/conversations/{id:guid}/join", async (Guid id, JoinConversationRequest request, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.JoinConversationAsync(id, request, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 7. POST /conversations/{id}/messages - Gui tin nhan qua REST (broadcast SignalR + publish RabbitMQ)
app.MapPost("/conversations/{id:guid}/messages", async (Guid id, SendMessageRequest request, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.SendMessageAsync(id, request, ct);
    return result.IsSuccess
        ? Results.Created($"/conversations/{id}/messages", result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 8. GET /conversations/{id}/summary - Thong ke hoi thoai (duoc History Worker cap nhat)
app.MapGet("/conversations/{id:guid}/summary", async (Guid id, IChatService chatService, CancellationToken ct) =>
{
    var summary = await chatService.GetSummaryAsync(id, ct);
    return summary is null
        ? Results.NotFound(new ApiError("CONVERSATION_NOT_FOUND", "Khong tim thay phien ho tro."))
        : Results.Ok(summary);
});

// 9. GET /conversations/{id}/events - Audit log su kien da xu ly boi History Worker
app.MapGet("/conversations/{id:guid}/events", async (Guid id, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.GetEventLogsAsync(id, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// SignalR Hub
app.MapHub<ChatHub>("/hubs/chat");

app.Run();

static async Task EnsureDatabaseReadyAsync(IServiceProvider services, ILogger logger)
{
    const int maxAttempts = 10;
    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
            await db.Database.EnsureCreatedAsync();
            logger.LogInformation("PostgreSQL schema is ready.");
            return;
        }
        catch (Exception ex) when (attempt < maxAttempts)
        {
            logger.LogWarning(ex, "Database not ready yet (attempt {Attempt}/{Max}). Retrying in 2s...", attempt, maxAttempts);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
