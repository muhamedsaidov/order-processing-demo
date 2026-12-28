namespace Messaging.Outbox;

/// <summary>
/// An event stored in the same transaction as the business change that caused it.
/// </summary>
public sealed class OutboxMessage
{
    /// <summary>Sent as a Kafka header; consumers use it to recognise duplicates.</summary>
    public Guid Id { get; private set; }

    /// <summary>Database-generated number that defines the publishing order.</summary>
    public long Sequence { get; private set; }

    public string Topic { get; private set; } = null!;
    public string Key { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    private OutboxMessage()
    {
    }

    public static OutboxMessage Create<T>(string topic, string key, T message, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        Topic = topic,
        Key = key,
        Payload = MessageSerializer.Serialize(message),
        CreatedAt = now
    };

    public void MarkPublished(DateTimeOffset now) => PublishedAt = now;
}
