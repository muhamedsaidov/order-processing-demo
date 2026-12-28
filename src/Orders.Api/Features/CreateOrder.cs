using Messaging.Contracts;
using Messaging.Outbox;
using Orders.Api.Domain;
using Orders.Api.Infrastructure;

namespace Orders.Api.Features;

public sealed record CreateOrderCommand(Guid CustomerId, string Currency, IReadOnlyList<CreateOrderItem> Items);

public sealed class CreateOrderHandler(
    OrdersDbContext db,
    TimeProvider timeProvider,
    ILogger<CreateOrderHandler> logger)
{
    public async Task<Guid> HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var items = command.Items.Select(item => new OrderItem(item.Sku, item.Quantity, item.UnitPrice));
        var order = Order.Create(command.CustomerId, command.Currency, items, now);

        db.Orders.Add(order);

        // The event is saved in the same transaction as the order, so neither can exist without the other.
        db.OutboxMessages.Add(OutboxMessage.Create(
            Topics.OrderCreated,
            key: order.Id.ToString(),
            new OrderCreated(order.Id, order.TotalAmount, order.Currency),
            now));

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Order {OrderId} created for {Amount} {Currency}", order.Id, order.TotalAmount, order.Currency);

        return order.Id;
    }
}
