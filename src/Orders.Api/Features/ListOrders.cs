using Microsoft.EntityFrameworkCore;
using Orders.Api.Domain;
using Orders.Api.Infrastructure;

namespace Orders.Api.Features;

public sealed record ListOrdersQuery(int Page, int PageSize, OrderStatus? Status);

public sealed class ListOrdersHandler(OrdersDbContext db)
{
    public async Task<PagedResponse<OrderSummary>> HandleAsync(
        ListOrdersQuery query,
        CancellationToken cancellationToken)
    {
        var orders = db.Orders.AsNoTracking();

        if (query.Status is { } status)
        {
            orders = orders.Where(order => order.Status == status);
        }

        var totalCount = await orders.CountAsync(cancellationToken);

        var items = await orders
            .OrderByDescending(order => order.CreatedAt)
            .ThenByDescending(order => order.Id) // makes the order stable when timestamps are equal
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(order => new OrderSummary(
                order.Id, order.CustomerId, order.Status, order.Currency, order.TotalAmount, order.CreatedAt))
            .ToListAsync(cancellationToken);

        return new PagedResponse<OrderSummary>(items, query.Page, query.PageSize, totalCount);
    }
}
