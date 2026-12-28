using Microsoft.EntityFrameworkCore;
using Orders.Api.Infrastructure;

namespace Orders.Api.Features;

public sealed record CancelOrderCommand(Guid OrderId);

public sealed class CancelOrderHandler(
    OrdersDbContext db,
    TimeProvider timeProvider,
    ILogger<CancelOrderHandler> logger)
{
    /// <returns><c>false</c> when the order does not exist.</returns>
    public async Task<bool> HandleAsync(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await db.Orders.SingleOrDefaultAsync(order => order.Id == command.OrderId, cancellationToken);

        if (order is null)
        {
            return false;
        }

        order.Cancel(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Order {OrderId} cancelled", order.Id);
        return true;
    }
}
