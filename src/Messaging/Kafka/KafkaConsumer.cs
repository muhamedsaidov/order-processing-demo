using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Messaging.Contracts;
using Messaging.Inbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Messaging.Kafka;

/// <summary>
/// Reads one topic and applies every message exactly once to the service's database:
/// <list type="bullet">
/// <item>a duplicate is recognised by its id in the inbox table and skipped;</item>
/// <item>a failed message is retried with exponential backoff, then moved to the dead-letter topic;</item>
/// <item>a malformed message goes to the dead-letter topic at once, because a retry cannot fix it;</item>
/// <item>during a database or Kafka outage the message is kept and read again later.</item>
/// </list>
/// </summary>
public sealed class KafkaConsumer<TMessage, TDbContext>(
    string topic,
    IServiceScopeFactory scopeFactory,
    IProducer<string, string> producer,
    IOptions<MessagingOptions> options,
    TimeProvider timeProvider,
    ILogger<KafkaConsumer<TMessage, TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext
{
    private readonly MessagingOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Consume() blocks its thread, so do not hold up the start of the host.
        await Task.Yield();

        var config = new ConsumerConfig
        {
            BootstrapServers = _options.BootstrapServers,
            GroupId = _options.ConsumerGroup,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            // The offset is committed by hand, only after the message has been handled.
            EnableAutoCommit = false
        };

        using var consumer = new ConsumerBuilder<string, string>(config)
            .SetErrorHandler((_, error) => logger.LogWarning("Kafka consumer error: {Reason}", error.Reason))
            .Build();

        consumer.Subscribe(topic);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await ConsumeNextAsync(consumer, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            // Leave the group at once, so that another instance can take over the partitions.
            consumer.Close();
        }
    }

    private async Task ConsumeNextAsync(IConsumer<string, string> consumer, CancellationToken cancellationToken)
    {
        ConsumeResult<string, string>? result = null;

        try
        {
            result = consumer.Consume(cancellationToken);
            await ProcessAsync(result, cancellationToken);
            consumer.Commit(result);
        }
        catch (Exception exception) when (IsOutage(exception))
        {
            logger.LogError(exception, "Infrastructure is unavailable, pausing for {Pause}", _options.OutagePause);

            if (result is not null)
            {
                Rewind(consumer, result);
            }

            await Task.Delay(_options.OutagePause, timeProvider, cancellationToken);
        }
    }

    private async Task ProcessAsync(ConsumeResult<string, string> result, CancellationToken cancellationToken)
    {
        Guid messageId;
        TMessage message;

        try
        {
            messageId = ReadMessageId(result.Message);
            message = MessageSerializer.Deserialize<TMessage>(result.Message.Value);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentNullException)
        {
            await DeadLetterAsync(result, exception, cancellationToken);
            return;
        }

        using var logScope = logger.BeginScope("Message {MessageId} from {Topic}", messageId, topic);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await HandleOnceAsync(messageId, message, cancellationToken);
                return;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && !IsOutage(exception))
            {
                if (attempt >= _options.MaxAttempts)
                {
                    await DeadLetterAsync(result, exception, cancellationToken);
                    return;
                }

                var delay = _options.RetryBaseDelay * Math.Pow(2, attempt - 1);
                logger.LogWarning(
                    exception,
                    "Attempt {Attempt} of {MaxAttempts} failed, next one in {Delay}",
                    attempt,
                    _options.MaxAttempts,
                    delay);

                await Task.Delay(delay, timeProvider, cancellationToken);
            }
        }
    }

    private async Task HandleOnceAsync(Guid messageId, TMessage message, CancellationToken cancellationToken)
    {
        // A new scope per attempt: a DbContext must not be reused after a failure.
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var handler = scope.ServiceProvider.GetRequiredService<IMessageHandler<TMessage>>();

        if (await db.Set<InboxMessage>().AnyAsync(inbox => inbox.Id == messageId, cancellationToken))
        {
            logger.LogInformation("Duplicate message skipped");
            return;
        }

        db.Set<InboxMessage>().Add(new InboxMessage(messageId, timeProvider.GetUtcNow()));
        await handler.HandleAsync(message, cancellationToken);

        // One SaveChanges is one transaction: business changes, inbox and outbox are saved together.
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task DeadLetterAsync(
        ConsumeResult<string, string> result,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var headers = new Headers();
        foreach (var header in result.Message.Headers)
        {
            headers.Add(header.Key, header.GetValueBytes());
        }

        headers.Add(MessageHeaders.DeadLetterReason, Encoding.UTF8.GetBytes(exception.Message));
        headers.Add(MessageHeaders.DeadLetterSource, Encoding.UTF8.GetBytes(result.TopicPartitionOffset.ToString()));

        await producer.ProduceAsync(
            Topics.DeadLetter(topic),
            new Message<string, string> { Key = result.Message.Key, Value = result.Message.Value, Headers = headers },
            cancellationToken);

        logger.LogError(exception, "Message at {Source} moved to the dead-letter topic", result.TopicPartitionOffset);
    }

    private void Rewind(IConsumer<string, string> consumer, ConsumeResult<string, string> result)
    {
        try
        {
            consumer.Seek(result.TopicPartitionOffset);
        }
        catch (KafkaException exception)
        {
            // The partition was reassigned. Its new owner starts from the last committed offset.
            logger.LogWarning(exception, "Could not rewind to {Source}", result.TopicPartitionOffset);
        }
    }

    private static Guid ReadMessageId(Message<string, string> message) =>
        message.Headers.TryGetLastBytes(MessageHeaders.MessageId, out var bytes)
            ? Guid.Parse(Encoding.UTF8.GetString(bytes))
            : throw new FormatException($"Header '{MessageHeaders.MessageId}' is missing.");

    private static bool IsOutage(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is KafkaException or NpgsqlException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }
}
