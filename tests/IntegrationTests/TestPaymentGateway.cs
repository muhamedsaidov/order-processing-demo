using System.Collections.Concurrent;
using Npgsql;
using Payments.Worker;

namespace IntegrationTests;

/// <summary>Counts charges and fails on demand, depending on the amount.</summary>
public sealed class TestPaymentGateway : IPaymentGateway
{
    public const decimal FailsTwice = 111.11m;
    public const decimal AlwaysFails = 222.22m;
    public const decimal Declined = 333.33m;
    public const decimal DatabaseOutage = 444.44m;

    private readonly ConcurrentDictionary<Guid, int> _calls = new();

    public int CallsFor(Guid orderId) => _calls.GetValueOrDefault(orderId);

    public Task<ChargeResult> ChargeAsync(
        Guid idempotencyKey,
        decimal amount,
        string currency,
        CancellationToken cancellationToken)
    {
        var call = _calls.AddOrUpdate(idempotencyKey, 1, (_, calls) => calls + 1);

        return amount switch
        {
            FailsTwice when call <= 2 => throw new HttpRequestException("Provider is temporarily unavailable"),
            AlwaysFails => throw new HttpRequestException("Provider is broken"),
            // More failures than MaxAttempts: only a message that is kept during an outage survives this.
            DatabaseOutage when call <= 5 => throw new NpgsqlException("Connection refused", new IOException()),
            Declined => Task.FromResult(new ChargeResult(false, "Card declined")),
            _ => Task.FromResult(new ChargeResult(true))
        };
    }
}
