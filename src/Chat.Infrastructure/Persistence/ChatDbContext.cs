using Chat.Infrastructure.Entities;
using Microsoft.EntityFrameworkCore;

namespace Chat.Infrastructure.Persistence;

public sealed class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<ConversationEntity> Conversations => Set<ConversationEntity>();
    public DbSet<MessageEntity> Messages => Set<MessageEntity>();
    public DbSet<ConversationEventLogEntity> ConversationEventLogs => Set<ConversationEventLogEntity>();
    public DbSet<ConversationNoteEntity> ConversationNotes => Set<ConversationNoteEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Department).HasMaxLength(100);

            entity.HasIndex(x => x.Email).IsUnique();
            entity.HasIndex(x => x.Role);
        });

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
            entity.Property(x => x.Category).HasMaxLength(100).IsRequired().HasDefaultValue("General");
            entity.Property(x => x.Priority).HasMaxLength(32).IsRequired().HasDefaultValue("Normal");
            entity.Property(x => x.RatingComment).HasMaxLength(1000);

            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => x.CustomerId);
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

        modelBuilder.Entity<ConversationNoteEntity>(entity =>
        {
            entity.ToTable("conversation_notes");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.AuthorId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.AuthorName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AuthorRole).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Content).HasMaxLength(2000).IsRequired();

            entity.HasIndex(x => new { x.ConversationId, x.CreatedAt });

            entity.HasOne(x => x.Conversation)
                .WithMany(c => c.Notes)
                .HasForeignKey(x => x.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
