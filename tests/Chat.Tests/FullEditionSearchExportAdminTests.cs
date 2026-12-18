using Chat.Contracts;
using Chat.Infrastructure.Entities;
using Chat.Tests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Chat.Tests;

public sealed class FullEditionSearchExportAdminTests
{
    // ===== Search & Filter =====

    [Fact]
    public async Task SearchConversations_FiltersByStatusCategoryPriorityAndQueryText()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var t0 = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var convBillingId = Guid.NewGuid();
        var convTechId = Guid.NewGuid();
        var convClosedId = Guid.NewGuid();

        db.Conversations.AddRange(
            new ConversationEntity
            {
                Id = convBillingId,
                CustomerId = "cust-hoa-01",
                CustomerName = "Nguyen Thi Hoa",
                Subject = "Hoan tien don hang #DH882",
                Category = TicketCategories.OrdersAndBilling,
                Priority = TicketPriorities.Urgent,
                Status = ConversationStatuses.Waiting,
                CreatedAt = t0
            },
            new ConversationEntity
            {
                Id = convTechId,
                CustomerId = "cust-nam-02",
                CustomerName = "Tran Van Nam",
                Subject = "Loi dang nhap app mobile",
                Category = TicketCategories.TechnicalSupport,
                Priority = TicketPriorities.High,
                AgentId = "minh.agent@support.vn",
                AgentName = "Tu van vien Minh",
                Status = ConversationStatuses.Active,
                CreatedAt = t0.AddMinutes(5)
            },
            new ConversationEntity
            {
                Id = convClosedId,
                CustomerId = "cust-linh-03",
                CustomerName = "Le Khanh Linh",
                Subject = "Tu van goi dich vu",
                Category = TicketCategories.General,
                Priority = TicketPriorities.Normal,
                AgentId = "lan.agent@support.vn",
                AgentName = "Tu van vien Lan",
                Status = ConversationStatuses.Closed,
                CreatedAt = t0.AddMinutes(10),
                ClosedAt = t0.AddMinutes(20)
            });
        await db.SaveChangesAsync();

        // Filter by status
        var activeOnly = await service.SearchConversationsAsync(status: "active");
        Assert.Equal(convTechId, Assert.Single(activeOnly).Id);

        // Filter by category (case-insensitive)
        var billingOnly = await service.SearchConversationsAsync(category: "orders & billing");
        Assert.Equal(convBillingId, Assert.Single(billingOnly).Id);

        // Filter by priority
        var urgentOnly = await service.SearchConversationsAsync(priority: "URGENT");
        Assert.Equal(convBillingId, Assert.Single(urgentOnly).Id);

        // Search q matching Subject
        var bySubject = await service.SearchConversationsAsync(q: "DH882");
        Assert.Equal(convBillingId, Assert.Single(bySubject).Id);

        // Search q matching CustomerName
        var byCustomerName = await service.SearchConversationsAsync(q: "van nam");
        Assert.Equal(convTechId, Assert.Single(byCustomerName).Id);

        // Search q matching AgentName
        var byAgentName = await service.SearchConversationsAsync(q: "vien lan");
        Assert.Equal(convClosedId, Assert.Single(byAgentName).Id);

        // Search q matching ID prefix (without dashes)
        var idPrefix = convTechId.ToString("N")[..8];
        var byIdPrefix = await service.SearchConversationsAsync(q: idPrefix);
        Assert.Equal(convTechId, Assert.Single(byIdPrefix).Id);

        // Combined filters: status + category + priority + q
        var combinedMatch = await service.SearchConversationsAsync(
            status: ConversationStatuses.Active,
            q: "mobile",
            category: TicketCategories.TechnicalSupport,
            priority: TicketPriorities.High);
        Assert.Equal(convTechId, Assert.Single(combinedMatch).Id);

        var combinedMismatch = await service.SearchConversationsAsync(
            status: ConversationStatuses.Closed,
            category: TicketCategories.TechnicalSupport);
        Assert.Empty(combinedMismatch);
    }

    // ===== Transcript Export =====

    [Fact]
    public async Task GetExportData_ReturnsConversationMetadataSummaryAndOrderedMessages()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var convId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 6, 2, 10, 0, 0, TimeSpan.Zero);

        db.Conversations.Add(new ConversationEntity
        {
            Id = convId,
            CustomerId = "cust-exp-1",
            CustomerName = "Pham Quoc Bao",
            Subject = "Xuat hoa don VAT",
            Category = TicketCategories.OrdersAndBilling,
            Priority = TicketPriorities.High,
            AgentId = "lan.agent@support.vn",
            AgentName = "Tu van vien Lan",
            Status = ConversationStatuses.Closed,
            CreatedAt = t0,
            JoinedAt = t0.AddSeconds(10),
            FirstAgentReplyAt = t0.AddSeconds(20),
            LastMessageAt = t0.AddSeconds(50),
            ClosedAt = t0.AddMinutes(2),
            MessageCount = 3,
            CustomerMessageCount = 2,
            AgentMessageCount = 1,
            Rating = 5,
            RatingComment = "Rat hai long"
        });

        // Insert messages out of chronological order to verify sorting
        var m2 = new MessageEntity
        {
            Id = Guid.NewGuid(),
            ConversationId = convId,
            SenderId = "lan.agent@support.vn",
            SenderName = "Tu van vien Lan",
            SenderRole = SenderRoles.Agent,
            Content = "Da gui hoa don qua email cua anh.",
            SentAt = t0.AddSeconds(20),
            PersistedAt = t0.AddSeconds(21)
        };
        var m3 = new MessageEntity
        {
            Id = Guid.NewGuid(),
            ConversationId = convId,
            SenderId = "cust-exp-1",
            SenderName = "Pham Quoc Bao",
            SenderRole = SenderRoles.Customer,
            Content = "Cam on shop!",
            SentAt = t0.AddSeconds(50),
            PersistedAt = t0.AddSeconds(51)
        };
        var m1 = new MessageEntity
        {
            Id = Guid.NewGuid(),
            ConversationId = convId,
            SenderId = "cust-exp-1",
            SenderName = "Pham Quoc Bao",
            SenderRole = SenderRoles.Customer,
            Content = "Cho minh xin hoa don VAT don #55",
            SentAt = t0.AddSeconds(5),
            PersistedAt = t0.AddSeconds(6)
        };

        db.Messages.AddRange(m2, m3, m1);
        await db.SaveChangesAsync();

        var exportResult = await service.GetExportDataAsync(convId);

        Assert.True(exportResult.IsSuccess);
        Assert.Equal(200, exportResult.StatusCode);
        Assert.NotNull(exportResult.Value);

        var export = exportResult.Value!;
        Assert.Equal(convId, export.Conversation.Id);
        Assert.Equal("Pham Quoc Bao", export.Conversation.CustomerName);
        Assert.Equal("Xuat hoa don VAT", export.Conversation.Subject);
        Assert.Equal(TicketCategories.OrdersAndBilling, export.Conversation.Category);
        Assert.Equal(TicketPriorities.High, export.Conversation.Priority);
        Assert.Equal(5, export.Conversation.Rating);

        Assert.Equal(3, export.Summary.TotalMessages);
        Assert.Equal(2, export.Summary.CustomerMessages);
        Assert.Equal(1, export.Summary.AgentMessages);
        Assert.Equal(20.0, export.Summary.FirstResponseSeconds);
        Assert.Equal(120.0, export.Summary.DurationSeconds);

        Assert.Equal(3, export.Messages.Count);
        Assert.Equal([m1.Id, m2.Id, m3.Id], export.Messages.Select(m => m.Id).ToArray());
    }

    [Fact]
    public async Task GetExportData_MissingConversation_Returns404()
    {
        var (service, db, _, _) = TestDbFactory.CreateChatService();
        await using var _ = db;

        var result = await service.GetExportDataAsync(Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("CONVERSATION_NOT_FOUND", result.Error?.Code);
    }

    // ===== Admin Agent Creation & User Listing =====

    [Fact]
    public async Task CreateAgent_ValidRequest_Returns201_WithAgentRoleDepartmentAndHashedPassword()
    {
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.CreateAgentAsync(
            new CreateAgentRequest(
                "  Hoa.Agent@Support.VN ",
                "  Tu van vien Hoa  ",
                "AgentPass@2026",
                "  VIP Care  "));

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.NotNull(result.Value);

        var dto = result.Value!;
        Assert.Equal("hoa.agent@support.vn", dto.Email);
        Assert.Equal("Tu van vien Hoa", dto.FullName);
        Assert.Equal(UserRoles.Agent, dto.Role);
        Assert.Equal("VIP Care", dto.Department);

        var persisted = await db.Users.AsNoTracking().SingleAsync(u => u.Id == dto.Id);
        Assert.Equal(UserRoles.Agent, persisted.Role);
        Assert.Equal("VIP Care", persisted.Department);
        Assert.NotEqual("AgentPass@2026", persisted.PasswordHash);
        var verify = hasher.VerifyHashedPassword(persisted, persisted.PasswordHash, "AgentPass@2026");
        Assert.NotEqual(PasswordVerificationResult.Failed, verify);

        // Newly created agent can immediately log in
        var login = await authService.LoginAsync(new LoginRequest("hoa.agent@support.vn", "AgentPass@2026"));
        Assert.True(login.IsSuccess);
        Assert.Equal(UserRoles.Agent, login.Value!.User.Role);
    }

    [Fact]
    public async Task CreateAgent_DuplicateEmail_Returns409Conflict()
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var first = await authService.CreateAgentAsync(
            new CreateAgentRequest("dup.agent@support.vn", "Agent One", "Strong@123", "Billing"));
        Assert.True(first.IsSuccess);
        Assert.Equal(201, first.StatusCode);

        var duplicate = await authService.CreateAgentAsync(
            new CreateAgentRequest("DUP.AGENT@SUPPORT.VN", "Agent Two", "Strong@456", "Tech"));

        Assert.False(duplicate.IsSuccess);
        Assert.Equal(409, duplicate.StatusCode);
        Assert.Equal("EMAIL_EXISTS", duplicate.Error?.Code);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("abc")]
    [InlineData("a")]
    public async Task CreateAgent_WeakPassword_Returns400(string weakPassword)
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.CreateAgentAsync(
            new CreateAgentRequest("weak.agent@support.vn", "Weak Agent", weakPassword, "Tech"));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("WEAK_PASSWORD", result.Error?.Code);
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Theory]
    [InlineData("", "Name", "Strong@123", "INVALID_AGENT_REQUEST")]
    [InlineData("agent@support.vn", "   ", "Strong@123", "INVALID_AGENT_REQUEST")]
    [InlineData("agent@support.vn", "Name", "", "INVALID_AGENT_REQUEST")]
    [InlineData("not-an-email", "Name", "Strong@123", "INVALID_EMAIL")]
    public async Task CreateAgent_InvalidFields_Returns400(string email, string fullName, string password, string expectedCode)
    {
        var (authService, db, _, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        var result = await authService.CreateAgentAsync(new CreateAgentRequest(email, fullName, password, "Tech"));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal(expectedCode, result.Error?.Code);
    }

    [Fact]
    public async Task GetAllUsers_ReturnsAllRolesIncludingNewlyCreatedAgents()
    {
        var (authService, db, hasher, _) = TestDbFactory.CreateAuthService();
        await using var _ = db;

        await Chat.Api.Auth.DatabaseSeeder.SeedDefaultUsersAsync(db, hasher);
        await authService.CreateAgentAsync(
            new CreateAgentRequest("extra.agent@support.vn", "Extra Agent", "Extra@123", "Support"));

        var users = await authService.GetAllUsersAsync();

        Assert.Equal(5, users.Count);
        Assert.Contains(users, u => u.Email == "admin@support.vn" && u.Role == UserRoles.Admin);
        Assert.Contains(users, u => u.Email == "extra.agent@support.vn" && u.Role == UserRoles.Agent);
        Assert.Contains(users, u => u.Email == "khachhang@gmail.com" && u.Role == UserRoles.Customer);
    }
}
