namespace Messaging.Contracts;

/// <summary>Published by Orders.Api when an order is accepted and waits for payment.</summary>
public sealed record OrderCreated(Guid OrderId, decimal Amount, string Currency);

/// <summary>Published by Payments.Worker when a payment attempt has a final result.</summary>
public sealed record PaymentProcessed(Guid OrderId, Guid PaymentId, bool Succeeded, string? FailureReason);
