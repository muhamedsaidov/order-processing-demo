using Confluent.Kafka;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Orders.Api.Infrastructure;

/// <summary>
/// Reports Degraded, not Unhealthy: without Kafka the API still accepts orders,
/// and their events wait in the outbox.
/// </summary>
public sealed class KafkaHealthCheck(IProducer<string, string> producer) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            try
            {
                using var admin = new DependentAdminClientBuilder(producer.Handle).Build();
                admin.GetMetadata(TimeSpan.FromSeconds(2));
                return HealthCheckResult.Healthy();
            }
            catch (KafkaException exception)
            {
                return HealthCheckResult.Degraded("Kafka is unavailable", exception);
            }
        }, cancellationToken);
}
