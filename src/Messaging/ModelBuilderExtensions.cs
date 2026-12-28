using Messaging.Inbox;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Messaging;

public static class ModelBuilderExtensions
{
    /// <summary>Adds the outbox and inbox tables to a service's own database.</summary>
    public static ModelBuilder AddMessagingTables(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable("outbox_messages");
            outbox.HasKey(message => message.Id);
            outbox.Property(message => message.Id).ValueGeneratedNever();
            outbox.Property(message => message.Sequence).UseIdentityAlwaysColumn();
            outbox.Property(message => message.Topic).HasMaxLength(200);
            outbox.Property(message => message.Key).HasMaxLength(200);
            outbox.Property(message => message.Payload).HasColumnType("jsonb");

            // Partial index: it stays small because published rows leave it.
            outbox.HasIndex(message => message.Sequence).HasFilter("published_at IS NULL");
        });

        modelBuilder.Entity<InboxMessage>(inbox =>
        {
            inbox.ToTable("inbox_messages");
            inbox.HasKey(message => message.Id);
            inbox.Property(message => message.Id).ValueGeneratedNever();
        });

        return modelBuilder;
    }
}
