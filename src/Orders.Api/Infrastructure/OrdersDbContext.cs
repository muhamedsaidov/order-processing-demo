using Messaging;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Orders.Api.Domain;

namespace Orders.Api.Infrastructure;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddMessagingTables();

        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders");
            order.HasKey(o => o.Id);
            order.Property(o => o.Id).ValueGeneratedNever();
            order.Property(o => o.Currency).HasMaxLength(3).IsFixedLength();
            order.Property(o => o.TotalAmount).HasPrecision(18, 2);
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(32);
            order.Property(o => o.PaymentFailureReason).HasMaxLength(500);
            order.Property(o => o.Version).IsRowVersion();
            order.HasIndex(o => new { o.CreatedAt, o.Id }).IsDescending();

            order.OwnsMany(o => o.Items, item =>
            {
                item.ToTable("order_items");
                item.WithOwner().HasForeignKey("OrderId");
                item.Property<int>("Id");
                item.HasKey("OrderId", "Id");
                item.Property(i => i.Sku).HasMaxLength(64);
                item.Property(i => i.UnitPrice).HasPrecision(18, 2);
            });
        });
    }
}
