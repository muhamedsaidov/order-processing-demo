namespace Messaging.Kafka;

/// <summary>
/// Handles one message. The handler only changes tracked entities; the consumer saves them
/// together with the inbox record, so the handler must not call SaveChanges itself.
/// </summary>
public interface IMessageHandler<in TMessage>
{
    Task HandleAsync(TMessage message, CancellationToken cancellationToken);
}
