namespace Messaging.Kafka;

public static class MessageHeaders
{
    public const string MessageId = "message-id";
    public const string DeadLetterReason = "dlq-reason";
    public const string DeadLetterSource = "dlq-source";
}
