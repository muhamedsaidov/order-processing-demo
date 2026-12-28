using Microsoft.Extensions.Options;

namespace Payments.Worker;

public sealed record ChargeResult(bool Succeeded, string? DeclineReason = null);

/// <summary>
/// Boundary to a payment provider. A decline is a normal result; an exception means
/// a technical failure and causes a retry.
/// </summary>
public interface IPaymentGateway
{
    /// <param name="idempotencyKey">
    /// The same key must never charge twice: the call is repeated if the worker stops before it saves the result.
    /// </param>
    Task<ChargeResult> ChargeAsync(
        Guid idempotencyKey,
        decimal amount,
        string currency,
        CancellationToken cancellationToken);
}

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>Larger amounts are declined, to make the failure path easy to demonstrate.</summary>
    public decimal DeclineAbove { get; init; } = 10_000m;
}

/// <summary>No real provider is involved: the result depends only on the amount.</summary>
public sealed class SimulatedPaymentGateway(IOptions<PaymentOptions> options) : IPaymentGateway
{
    public async Task<ChargeResult> ChargeAsync(
        Guid idempotencyKey,
        decimal amount,
        string currency,
        CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);

        return amount > options.Value.DeclineAbove
            ? new ChargeResult(false, "Amount exceeds the payment limit")
            : new ChargeResult(true);
    }
}
