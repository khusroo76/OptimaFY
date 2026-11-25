using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OptimaFY.Core.Messaging;

/// <summary>
/// Idempotent Kafka producer (acks=all, enable.idempotence=true). Publishing from application code
/// never happens directly: services write to the outbox and the dispatcher publishes.
/// </summary>
public sealed class KafkaEventBus : IEventBus, IDisposable
{
    private readonly IProducer<string, string> _producer;
    private readonly KafkaOptions _options;
    private readonly ILogger<KafkaEventBus> _logger;

    public KafkaEventBus(IOptions<KafkaOptions> options, ILogger<KafkaEventBus> logger)
    {
        _options = options.Value;
        _logger = logger;

        var config = new ProducerConfig
        {
            BootstrapServers = _options.BootstrapServers,
            ClientId = _options.ClientId,
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageTimeoutMs = _options.MessageTimeoutMs,
            LingerMs = 5,
        };

        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public Task PublishAsync(string topic, EventEnvelope envelope, CancellationToken cancellationToken = default) =>
        PublishRawAsync(
            topic,
            envelope.CaseId?.ToString() ?? envelope.EventId.ToString(),
            EventSerializer.Serialize(envelope),
            new Dictionary<string, string>
            {
                ["event-type"] = envelope.EventType,
                ["event-id"] = envelope.EventId.ToString(),
                ["version"] = envelope.Version.ToString(),
            },
            cancellationToken);

    public async Task PublishRawAsync(
        string topic,
        string key,
        string payload,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        var message = new Message<string, string>
        {
            Key = key,
            Value = payload,
            Headers = new Headers(),
        };

        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            message.Headers.Add(name, System.Text.Encoding.UTF8.GetBytes(value));
        }

        var result = await _producer.ProduceAsync(topic, message, cancellationToken);

        _logger.LogDebug("Published to {Topic} partition {Partition} offset {Offset}",
            result.Topic, result.Partition.Value, result.Offset.Value);
    }

    public void Dispose() => _producer.Dispose();
}
