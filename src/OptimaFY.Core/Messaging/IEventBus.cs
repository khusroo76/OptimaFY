namespace OptimaFY.Core.Messaging;

public interface IEventBus
{
    Task PublishAsync(string topic, EventEnvelope envelope, CancellationToken cancellationToken = default);

    /// <summary>Used by the outbox dispatcher and the dead letter path.</summary>
    Task PublishRawAsync(
        string topic,
        string key,
        string payload,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);
}

public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    public string BootstrapServers { get; set; } = "localhost:29092";

    public string ClientId { get; set; } = "optimafy";

    public int MessageTimeoutMs { get; set; } = 10_000;

    /// <summary>Set to false in tests / offline demos to use the in-memory bus.</summary>
    public bool Enabled { get; set; } = true;

    public int Partitions { get; set; } = 3;
}

public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>"Kafka" (default) or "InMemory".</summary>
    public string Provider { get; set; } = "Kafka";

    public bool UseInMemory => string.Equals(Provider, "InMemory", StringComparison.OrdinalIgnoreCase);
}
