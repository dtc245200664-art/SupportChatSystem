using Chat.Infrastructure.Entities;
using Microsoft.EntityFrameworkCore;

namespace Chat.Infrastructure.Persistence;

public sealed class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    public DbSet<ConversationEntity> Conversations => Set<ConversationEntity>();
    public DbSet<MessageEntity> Messages => Set<MessageEntity>();
    public DbSet<ConversationEventLogEntity> ConversationEventLogs => Set<ConversationEventLogEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConversationEntity>(entity =>
        {
            entity.ToTable("conversations");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.CustomerId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CustomerName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AgentId).HasMaxLength(100);
            entity.Property(x => x.AgentName).HasMaxLength(200);
            entity.Property(x => x.Subject).HasMaxLength(300);
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();

            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<MessageEntity>(entity =>
        {
            entity.ToTable("messages");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.SenderId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SenderName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SenderRole).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Content).HasMaxLength(4000).IsRequired();

            entity.HasIndex(x => new { x.ConversationId, x.SentAt });

            entity.HasOne(x => x.Conversation)
                .WithMany(c => c.Messages)
                .HasForeignKey(x => x.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ConversationEventLogEntity>(entity =>
        {
            entity.ToTable("conversation_event_logs");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.EventType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadJson).IsRequired();

            entity.HasIndex(x => x.EventId).IsUnique();
            entity.HasIndex(x => new { x.ConversationId, x.OccurredAt });

            entity.HasOne(x => x.Conversation)
                .WithMany(c => c.EventLogs)
                .HasForeignKey(x => x.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
