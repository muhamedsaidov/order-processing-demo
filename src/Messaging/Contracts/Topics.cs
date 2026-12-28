namespace Messaging.Contracts;

public static class Topics
{
    public const string OrderCreated = "orders.order-created.v1";
    public const string PaymentProcessed = "payments.payment-processed.v1";

    public static string DeadLetter(string topic) => $"{topic}.dlq";
}
