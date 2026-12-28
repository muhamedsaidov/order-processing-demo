using Microsoft.EntityFrameworkCore;
using Orders.Api.Infrastructure;

namespace Orders.Api.Features;

public sealed record GetOrderQuery(Guid OrderId);

public sealed class GetOrderHandler(OrdersDbContext db)
{
    public Task<OrderResponse?> HandleAsync(GetOrderQuery query, CancellationToken cancellationToken) =>
        db.Orders
            .AsNoTracking()
            .Where(order => order.Id == query.OrderId)
            .Select(order => new OrderResponse(
                order.Id,
                order.CustomerId,
                order.Status,
                order.PaymentFailureReason,
                order.Currency,
                order.TotalAmount,
                order.Items
                    .Select(item => new OrderItemResponse(
                        item.Sku, item.Quantity, item.UnitPrice, Math.Round(item.Quantity * item.UnitPrice, 2)))
                    .ToList(),
                order.CreatedAt,
                order.UpdatedAt))
            .SingleOrDefaultAsync(cancellationToken);
}
