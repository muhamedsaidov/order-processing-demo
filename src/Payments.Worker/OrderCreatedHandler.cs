using Messaging.Contracts;
using Messaging.Kafka;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Payments.Worker;

/// <summary>Charges the order and stores the result together with the event about it.</summary>
public sealed class OrderCreatedHandler(
    PaymentsDbContext db,
    IPaymentGateway gateway,
    TimeProvider timeProvider,
    ILogger<OrderCreatedHandler> logger) : IMessageHandler<OrderCreated>
{
    public async Task HandleAsync(OrderCreated message, CancellationToken cancellationToken)
    {
        // The inbox stops a repeated message. This check stops a second message about the same order.
        if (await db.Payments.AnyAsync(payment => payment.OrderId == message.OrderId, cancellationToken))
        {
            logger.LogWarning("Order {OrderId} already has a payment, message ignored", message.OrderId);
            return;
        }

        var result = await gateway.ChargeAsync(
            idempotencyKey: message.OrderId, message.Amount, message.Currency, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var payment = Payment.Create(message.OrderId, message.Amount, message.Currency, result, now);

        db.Payments.Add(payment);
        db.OutboxMessages.Add(OutboxMessage.Create(
            Topics.PaymentProcessed,
            key: message.OrderId.ToString(),
            new PaymentProcessed(message.OrderId, payment.Id, result.Succeeded, result.DeclineReason),
            now));

        logger.LogInformation(
            "Payment {PaymentId} for order {OrderId}: {Status}", payment.Id, message.OrderId, payment.Status);
    }
}
