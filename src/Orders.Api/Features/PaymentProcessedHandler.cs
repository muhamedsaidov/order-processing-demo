using Messaging.Contracts;
using Messaging.Kafka;
using Microsoft.EntityFrameworkCore;
using Orders.Api.Domain;
using Orders.Api.Infrastructure;

namespace Orders.Api.Features;

/// <summary>Applies the payment result to the order.</summary>
public sealed class PaymentProcessedHandler(
    OrdersDbContext db,
    TimeProvider timeProvider,
    ILogger<PaymentProcessedHandler> logger) : IMessageHandler<PaymentProcessed>
{
    public async Task HandleAsync(PaymentProcessed message, CancellationToken cancellationToken)
    {
        var order = await db.Orders.SingleAsync(order => order.Id == message.OrderId, cancellationToken);

        if (order.Status == OrderStatus.Cancelled)
        {
            // The customer cancelled while the payment was in progress. The order stays cancelled.
            // A real system would have to refund a successful payment here.
            logger.LogWarning(
                "Payment {PaymentId} (succeeded: {Succeeded}) arrived for cancelled order {OrderId}",
                message.PaymentId,
                message.Succeeded,
                order.Id);
            return;
        }

        var now = timeProvider.GetUtcNow();

        if (message.Succeeded)
        {
            order.MarkPaid(now);
        }
        else
        {
            order.MarkPaymentFailed(message.FailureReason ?? "Unknown reason", now);
        }

        logger.LogInformation("Order {OrderId} is now {Status}", order.Id, order.Status);
    }
}
