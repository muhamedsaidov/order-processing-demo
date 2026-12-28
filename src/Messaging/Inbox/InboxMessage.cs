namespace Messaging.Inbox;

/// <summary>
/// Marks a message as handled. Saved in the same transaction as the handler's changes;
/// the primary key makes it impossible to apply one message twice.
/// </summary>
public sealed class InboxMessage(Guid id, DateTimeOffset processedAt)
{
    public Guid Id { get; private set; } = id;
    public DateTimeOffset ProcessedAt { get; private set; } = processedAt;
}
