using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Messaging.Contracts;
using Npgsql;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

namespace IntegrationTests;

/// <summary>
/// PostgreSQL and Kafka in containers. When TEST_POSTGRES and TEST_KAFKA are set, the tests use
/// those servers instead, for machines without Docker. Topics must already exist there, and only
/// one test class can run at a time, because the classes would share the topics.
/// </summary>
public sealed class TestInfrastructure : IAsyncDisposable
{
    private static readonly string? ExternalPostgres = Environment.GetEnvironmentVariable("TEST_POSTGRES");
    private static readonly string? ExternalKafka = Environment.GetEnvironmentVariable("TEST_KAFKA");

    private readonly string _databaseSuffix = Guid.NewGuid().ToString("N")[..8];
    private PostgreSqlContainer? _postgres;
    private KafkaContainer? _kafka;

    public string BootstrapServers { get; private set; } = "";

    public async Task StartAsync()
    {
        if (ExternalPostgres is not null && ExternalKafka is not null)
        {
            BootstrapServers = ExternalKafka;
            return;
        }

        _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        _kafka = new KafkaBuilder("apache/kafka:4.3.2").Build();
        await Task.WhenAll(_postgres.StartAsync(), _kafka.StartAsync());

        BootstrapServers = _kafka.GetBootstrapAddress();
        await CreateTopicsAsync();
    }

    /// <summary>Each service gets its own database, created by its migrations.</summary>
    public string ConnectionString(string service) =>
        new NpgsqlConnectionStringBuilder(_postgres?.GetConnectionString() ?? ExternalPostgres)
        {
            Database = $"{service}_{_databaseSuffix}"
        }.ConnectionString;

    public Dictionary<string, string?> ServiceSettings(string connectionName) => new()
    {
        [$"ConnectionStrings:{connectionName}"] = ConnectionString(connectionName.ToLowerInvariant()),
        ["Database:MigrateOnStartup"] = "true",
        ["Messaging:BootstrapServers"] = BootstrapServers,
        ["Messaging:MaxAttempts"] = "3",
        ["Messaging:RetryBaseDelay"] = "00:00:00.050",
        ["Messaging:OutagePause"] = "00:00:00.100",
        ["Messaging:OutboxPollInterval"] = "00:00:00.100"
    };

    /// <summary>Reads every message that is in the topic now.</summary>
    public List<Message<string, string>> ReadTopic(string topic)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = BootstrapServers,
            GroupId = $"test-{Guid.NewGuid()}",
            EnableAutoCommit = false
        }).Build();

        using var admin = new DependentAdminClientBuilder(consumer.Handle).Build();
        var partitions = admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics.Single().Partitions;
        var messages = new List<Message<string, string>>();

        foreach (var partition in partitions.Select(p => new TopicPartition(topic, p.PartitionId)))
        {
            var end = consumer.QueryWatermarkOffsets(partition, TimeSpan.FromSeconds(10)).High.Value;
            consumer.Assign(new TopicPartitionOffset(partition, 0));

            for (long next = 0; next < end;)
            {
                var result = consumer.Consume(TimeSpan.FromSeconds(10))
                    ?? throw new TimeoutException($"Could not read {partition} up to offset {end}.");
                messages.Add(result.Message);
                next = result.Offset.Value + 1;
            }
        }

        return messages;
    }

    public async ValueTask DisposeAsync()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (_kafka is not null)
        {
            await _kafka.DisposeAsync();
        }
    }

    private async Task CreateTopicsAsync()
    {
        string[] topics = [Topics.OrderCreated, Topics.PaymentProcessed];

        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        await admin.CreateTopicsAsync(topics
            .SelectMany(topic => new[] { topic, Topics.DeadLetter(topic) })
            .Select(topic => new TopicSpecification { Name = topic, NumPartitions = 3, ReplicationFactor = 1 }));
    }
}
