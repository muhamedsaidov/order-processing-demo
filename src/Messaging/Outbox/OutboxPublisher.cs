using System.Text;
using Confluent.Kafka;
using Messaging.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Messaging.Outbox;

/// <summary>
/// Moves events from the outbox table to Kafka. If the process stops after Kafka has accepted
/// a batch but before the commit, the batch is sent again: delivery is at-least-once.
/// </summary>
public sealed class OutboxPublisher<TDbContext>(
    IServiceScopeFactory scopeFactory,
    IProducer<string, string> producer,
    IOptions<MessagingOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxPublisher<TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext
{
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var published = 0;

            try
            {
                published = await PublishBatchAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Nothing is lost: unpublished rows stay in the table until the next attempt.
                logger.LogError(exception, "Publishing the outbox failed, will try again");
            }

            if (published < BatchSize)
            {
                await Task.Delay(options.Value.OutboxPollInterval, timeProvider, stoppingToken);
            }
        }
    }

    private async Task<int> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // SKIP LOCKED lets several service instances publish different rows at the same time.
        var messages = await db.Set<OutboxMessage>()
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE published_at IS NULL
                ORDER BY sequence
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        if (messages.Count == 0)
        {
            return 0;
        }

        await Task.WhenAll(messages.Select(message =>
            producer.ProduceAsync(message.Topic, ToKafkaMessage(message), cancellationToken)));

        foreach (var message in messages)
        {
            message.MarkPublished(timeProvider.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Published {MessageCount} outbox messages", messages.Count);
        return messages.Count;
    }

    private static Message<string, string> ToKafkaMessage(OutboxMessage message) => new()
    {
        Key = message.Key,
        Value = message.Payload,
        Headers = new Headers { { MessageHeaders.MessageId, Encoding.UTF8.GetBytes(message.Id.ToString()) } }
    };
}
