using System.Globalization;
using System.Security.Claims;
using System.Text;
using Chat.Api.Auth;
using Chat.Api.Hubs;
using Chat.Api.Messaging;
using Chat.Api.Services;
using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Infrastructure.Messaging;
using Chat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ChatDb")
    ?? throw new InvalidOperationException("ConnectionStrings:ChatDb is required.");

builder.Services.AddDbContext<ChatDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/chat"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddSingleton<IChatEventPublisher, RabbitMqEventPublisher>();
builder.Services.AddSingleton<IPresenceTracker, PresenceTracker>();
builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();
builder.Services.AddSingleton<IPasswordHasher<UserEntity>, PasswordHasher<UserEntity>>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IChatService, ChatService>();
builder.Services.AddSignalR();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v2", new OpenApiInfo
    {
        Title = "SupportChatSystem API",
        Version = "v2.0",
        Description = "Distributed Customer Support Chat API (SignalR + RabbitMQ + PostgreSQL + JWT RBAC)"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT Bearer token."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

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
app.UseAuthentication();
app.UseAuthorization();

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v2/swagger.json", "SupportChatSystem API v2.0");
    options.RoutePrefix = "swagger";
});

// Health check
app.MapGet("/health", () => Results.Ok(new
{
    service = "Chat.Api",
    status = "healthy",
    timestamp = DateTimeOffset.UtcNow
}));

// ===== Enterprise Auth & RBAC Endpoints =====

app.MapPost("/auth/register", async (RegisterRequest request, IAuthService authService, CancellationToken ct) =>
{
    var result = await authService.RegisterAsync(request, ct);
    return result.IsSuccess
        ? Results.Created($"/auth/me", result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

app.MapPost("/auth/login", async (LoginRequest request, IAuthService authService, CancellationToken ct) =>
{
    var result = await authService.LoginAsync(request, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

app.MapGet("/auth/me", async (ClaimsPrincipal user, IAuthService authService, CancellationToken ct) =>
{
    var result = await authService.GetCurrentUserAsync(user, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
}).RequireAuthorization();

app.MapGet("/auth/agents", async (IAuthService authService, CancellationToken ct) =>
{
    var agents = await authService.GetAgentsAsync(ct);
    return Results.Ok(agents);
});

// ===== Admin Agent & User Management =====

app.MapPost("/admin/agents", async (CreateAgentRequest request, IAuthService authService, CancellationToken ct) =>
{
    var result = await authService.CreateAgentAsync(request, ct);
    return result.IsSuccess
        ? Results.Created($"/admin/users", result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
}).RequireAuthorization(policy => policy.RequireRole(UserRoles.Admin));

app.MapGet("/admin/users", async (IAuthService authService, CancellationToken ct) =>
{
    var users = await authService.GetAllUsersAsync(ct);
    return Results.Ok(users);
}).RequireAuthorization(policy => policy.RequireRole(UserRoles.Admin));

// ===== Company Overview Stats =====

app.MapGet("/stats/overview", async (IChatService chatService, CancellationToken ct) =>
{
    var stats = await chatService.GetOverviewStatsAsync(ct);
    return Results.Ok(stats);
});

// ===== Conversation Endpoints (De tai 16 + Enterprise Extensions) =====

// 1. POST /conversations - Tao phien ho tro moi (Waiting)
app.MapPost("/conversations", async (CreateConversationRequest request, ClaimsPrincipal user, IChatService chatService, CancellationToken ct) =>
{
    var effectiveRequest = request;
    if (user.Identity?.IsAuthenticated == true)
    {
        var customerId = string.IsNullOrWhiteSpace(request.CustomerId)
            ? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? string.Empty
            : request.CustomerId;
        var customerName = string.IsNullOrWhiteSpace(request.CustomerName)
            ? user.FindFirstValue(ClaimTypes.Name) ?? user.FindFirstValue(ClaimTypes.Email) ?? string.Empty
            : request.CustomerName;

        effectiveRequest = request with { CustomerId = customerId, CustomerName = customerName };
    }

    var result = await chatService.CreateConversationAsync(effectiveRequest, ct);
    return result.IsSuccess
        ? Results.Created($"/conversations/{result.Value!.Id}", result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 2. GET /conversations - Lay danh sach phien (?status=&q=&category=&priority=&mine=true)
app.MapGet("/conversations", async (
    string? status,
    string? q,
    string? category,
    string? priority,
    bool? mine,
    ClaimsPrincipal user,
    IChatService chatService,
    CancellationToken ct) =>
{
    string? customerId = null;
    string? customerEmail = null;
    string? agentId = null;
    string? agentEmail = null;

    if (mine == true && user.Identity?.IsAuthenticated == true)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
        if (user.IsInRole(UserRoles.Customer))
        {
            customerId = userId;
            customerEmail = email;
        }
        else if (user.IsInRole(UserRoles.Agent) || user.IsInRole(UserRoles.Admin))
        {
            agentId = userId;
            agentEmail = email;
        }
    }

    var list = await chatService.SearchConversationsAsync(
        status: status,
        q: q,
        category: category,
        priority: priority,
        customerId: customerId,
        customerEmail: customerEmail,
        agentId: agentId,
        agentEmail: agentEmail,
        ct: ct);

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

// 10. POST /conversations/{id}/rate - Danh gia chat luong ho tro (CSAT 1..5) sau khi dong phien
app.MapPost("/conversations/{id:guid}/rate", async (Guid id, RateConversationRequest request, IChatService chatService, CancellationToken ct) =>
{
    var result = await chatService.RateConversationAsync(id, request, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 11. GET /conversations/{id}/notes - Lay danh sach ghi chu noi bo (Agent/Admin)
app.MapGet("/conversations/{id:guid}/notes", async (Guid id, ClaimsPrincipal user, IChatService chatService, CancellationToken ct) =>
{
    if (user.Identity?.IsAuthenticated == true
        && !user.IsInRole(UserRoles.Agent)
        && !user.IsInRole(UserRoles.Admin))
    {
        return Results.Json(
            new ApiError("FORBIDDEN", "Chi nhan vien tu van hoac quan tri vien moi co quyen xem ghi chu noi bo."),
            statusCode: StatusCodes.Status403Forbidden);
    }

    var result = await chatService.GetNotesAsync(id, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 12. POST /conversations/{id}/notes - Them ghi chu noi bo (Agent/Admin)
app.MapPost("/conversations/{id:guid}/notes", async (Guid id, CreateConversationNoteRequest request, ClaimsPrincipal user, IChatService chatService, CancellationToken ct) =>
{
    var effectiveRequest = request;

    if (user.Identity?.IsAuthenticated == true)
    {
        if (!user.IsInRole(UserRoles.Agent) && !user.IsInRole(UserRoles.Admin))
        {
            return Results.Json(
                new ApiError("FORBIDDEN", "Chi nhan vien tu van hoac quan tri vien moi co quyen tao ghi chu noi bo."),
                statusCode: StatusCodes.Status403Forbidden);
        }

        var authorId = string.IsNullOrWhiteSpace(request.AuthorId)
            ? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.Email)
            : request.AuthorId;
        var authorName = string.IsNullOrWhiteSpace(request.AuthorName)
            ? user.FindFirstValue(ClaimTypes.Name) ?? user.FindFirstValue(ClaimTypes.Email)
            : request.AuthorName;
        var authorRole = string.IsNullOrWhiteSpace(request.AuthorRole)
            ? user.FindFirstValue(ClaimTypes.Role) ?? UserRoles.Agent
            : request.AuthorRole;

        effectiveRequest = request with
        {
            AuthorId = authorId,
            AuthorName = authorName,
            AuthorRole = authorRole
        };
    }
    else if (string.Equals(request.AuthorRole?.Trim(), UserRoles.Customer, StringComparison.OrdinalIgnoreCase))
    {
        return Results.Json(
            new ApiError("FORBIDDEN", "Khach hang khong co quyen tao ghi chu noi bo."),
            statusCode: StatusCodes.Status403Forbidden);
    }

    var result = await chatService.AddNoteAsync(id, effectiveRequest, ct);
    return result.IsSuccess
        ? Results.Created($"/conversations/{id}/notes", result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 13. POST /conversations/{id}/transfer - Chuyen tiep phien Active sang nhan vien khac
app.MapPost("/conversations/{id:guid}/transfer", async (Guid id, TransferConversationRequest request, ClaimsPrincipal user, IChatService chatService, CancellationToken ct) =>
{
    var effectiveRequest = request;
    if (string.IsNullOrWhiteSpace(request.TransferredBy) && user.Identity?.IsAuthenticated == true)
    {
        var by = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue(ClaimTypes.Name);
        effectiveRequest = request with { TransferredBy = by };
    }

    var result = await chatService.TransferConversationAsync(id, effectiveRequest, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 14. POST /conversations/{id}/reopen - Mo lai phien da dong (Closed -> Active)
app.MapPost("/conversations/{id:guid}/reopen", async (Guid id, ReopenConversationRequest? request, ClaimsPrincipal user, IChatService chatService, CancellationToken ct) =>
{
    var reopenedBy = request?.ReopenedBy;
    if (string.IsNullOrWhiteSpace(reopenedBy) && user.Identity?.IsAuthenticated == true)
    {
        reopenedBy = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue(ClaimTypes.Name);
    }

    var result = await chatService.ReopenConversationAsync(id, reopenedBy, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Json(result.Error, statusCode: result.StatusCode);
});

// 15. GET /conversations/{id}/export?format=txt|json - Xuat bien ban hoi thoai
app.MapGet("/conversations/{id:guid}/export", async (Guid id, string? format, IChatService chatService, CancellationToken ct) =>
{
    var normalizedFormat = string.IsNullOrWhiteSpace(format) ? "txt" : format.Trim().ToLowerInvariant();
    if (normalizedFormat is not ("txt" or "json"))
    {
        return Results.Json(
            new ApiError("INVALID_FORMAT", "Chi ho tro dinh dang 'txt' hoac 'json'."),
            statusCode: StatusCodes.Status400BadRequest);
    }

    var result = await chatService.GetExportDataAsync(id, ct);
    if (!result.IsSuccess)
    {
        return Results.Json(result.Error, statusCode: result.StatusCode);
    }

    var export = result.Value!;
    if (normalizedFormat == "json")
    {
        return Results.Ok(export);
    }

    var transcript = FormatTranscriptText(export);
    var bytes = Encoding.UTF8.GetBytes(transcript);
    return Results.File(bytes, "text/plain; charset=utf-8", $"conversation-{id:N}.txt");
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

            if (db.Database.IsNpgsql())
            {
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS users (
                        "Id" uuid NOT NULL PRIMARY KEY,
                        "Email" character varying(256) NOT NULL,
                        "FullName" character varying(200) NOT NULL,
                        "PasswordHash" character varying(512) NOT NULL,
                        "Role" character varying(32) NOT NULL,
                        "Department" character varying(100) NULL,
                        "CreatedAt" timestamp with time zone NOT NULL,
                        "LastLoginAt" timestamp with time zone NULL
                    );
                    CREATE UNIQUE INDEX IF NOT EXISTS "IX_users_Email" ON users ("Email");
                    CREATE INDEX IF NOT EXISTS "IX_users_Role" ON users ("Role");

                    ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "Category" character varying(100) NOT NULL DEFAULT 'General';
                    ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "Priority" character varying(32) NOT NULL DEFAULT 'Normal';
                    ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "Rating" integer NULL;
                    ALTER TABLE conversations ADD COLUMN IF NOT EXISTS "RatingComment" character varying(1000) NULL;
                    CREATE INDEX IF NOT EXISTS "IX_conversations_CustomerId" ON conversations ("CustomerId");

                    CREATE TABLE IF NOT EXISTS conversation_notes (
                        "Id" uuid NOT NULL PRIMARY KEY,
                        "ConversationId" uuid NOT NULL REFERENCES conversations("Id") ON DELETE CASCADE,
                        "AuthorId" character varying(100) NOT NULL,
                        "AuthorName" character varying(200) NOT NULL,
                        "AuthorRole" character varying(32) NOT NULL,
                        "Content" character varying(2000) NOT NULL,
                        "CreatedAt" timestamp with time zone NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_conversation_notes_ConversationId_CreatedAt" ON conversation_notes ("ConversationId", "CreatedAt");
                    """);
            }

            var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<UserEntity>>();
            await DatabaseSeeder.SeedDefaultUsersAsync(db, passwordHasher, logger);

            logger.LogInformation("PostgreSQL schema and seed accounts are ready.");
            return;
        }
        catch (Exception ex) when (attempt < maxAttempts)
        {
            logger.LogWarning(ex, "Database not ready yet (attempt {Attempt}/{Max}). Retrying in 2s...", attempt, maxAttempts);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

static string FormatTranscriptText(ConversationExportDto export)
{
    var c = export.Conversation;
    var s = export.Summary;
    var sb = new StringBuilder();
    sb.AppendLine("============================================================");
    sb.AppendLine("SUPPORT CHAT SYSTEM - CONVERSATION TRANSCRIPT");
    sb.AppendLine("============================================================");
    sb.AppendLine($"Conversation ID : {c.Id}");
    sb.AppendLine($"Subject         : {c.Subject ?? "(none)"}");
    sb.AppendLine($"Status          : {c.Status}");
    sb.AppendLine($"Category        : {c.Category}");
    sb.AppendLine($"Priority        : {c.Priority}");
    sb.AppendLine($"Customer        : {c.CustomerName} ({c.CustomerId})");
    sb.AppendLine($"Agent           : {(string.IsNullOrWhiteSpace(c.AgentName) ? "(unassigned)" : $"{c.AgentName} ({c.AgentId})")}");
    sb.AppendLine($"Created At      : {c.CreatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)}");
    if (c.JoinedAt.HasValue)
        sb.AppendLine($"Joined At       : {c.JoinedAt.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)}");
    if (c.ClosedAt.HasValue)
        sb.AppendLine($"Closed At       : {c.ClosedAt.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)}");
    if (c.Rating.HasValue)
        sb.AppendLine($"CSAT Rating     : {c.Rating}/5{(string.IsNullOrWhiteSpace(c.RatingComment) ? string.Empty : $" - {c.RatingComment}")}");
    sb.AppendLine($"Messages        : {s.TotalMessages} total ({s.CustomerMessages} customer, {s.AgentMessages} agent)");
    sb.AppendLine("------------------------------------------------------------");

    if (export.Messages.Count == 0)
    {
        sb.AppendLine("(No messages recorded)");
    }
    else
    {
        foreach (var msg in export.Messages)
        {
            var ts = msg.SentAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            sb.AppendLine($"[{ts} UTC] [{msg.SenderRole}] {msg.SenderName}: {msg.Content}");
        }
    }

    sb.AppendLine("============================================================");
    return sb.ToString();
}
