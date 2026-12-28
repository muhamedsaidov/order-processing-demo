using System.ComponentModel.DataAnnotations;

namespace Messaging.Kafka;

public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    [Required]
    public string BootstrapServers { get; init; } = "";

    [Required]
    public string ConsumerGroup { get; init; } = "";

    /// <summary>How many times a message is tried before it goes to the dead-letter topic.</summary>
    [Range(1, 20)]
    public int MaxAttempts { get; init; } = 5;

    /// <summary>Delay before the second attempt. It doubles for every next one.</summary>
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Pause before a message is read again when the database or Kafka is unavailable.</summary>
    public TimeSpan OutagePause { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan OutboxPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);
}
