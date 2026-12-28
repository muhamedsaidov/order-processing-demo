namespace Payments.Worker;

public enum PaymentStatus
{
    Succeeded,
    Declined
}

/// <summary>The final result of charging one order.</summary>
public sealed class Payment
{
    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public PaymentStatus Status { get; private set; }
    public string? DeclineReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Payment()
    {
    }

    public static Payment Create(
        Guid orderId,
        decimal amount,
        string currency,
        ChargeResult result,
        DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            OrderId = orderId,
            Amount = amount,
            Currency = currency,
            Status = result.Succeeded ? PaymentStatus.Succeeded : PaymentStatus.Declined,
            DeclineReason = result.DeclineReason,
            CreatedAt = now
        };
}
