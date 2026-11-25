using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace OptimaFY.Core.Messaging;

/// <summary>
/// In-process bus used by tests and by "Messaging:Provider=InMemory" offline runs.
/// Subscribers are invoked in registration order; every published message is retained in
/// <see cref="Published"/> so tests can assert on the event stream.
/// </summary>
public sealed class InMemoryEventBus : IEventBus
{
    private readonly ConcurrentDictionary<string, List<Func<EventEnvelope, CancellationToken, Task>>> _subscribers = new();
    private readonly ILogger<InMemoryEventBus>? _logger;

    public InMemoryEventBus(ILogger<InMemoryEventBus>? logger = null) => _logger = logger;

    public ConcurrentQueue<(string Topic, EventEnvelope Envelope)> Published { get; } = new();

    public IDisposable Subscribe(string topic, Func<EventEnvelope, CancellationToken, Task> handler)
    {
        var handlers = _subscribers.GetOrAdd(topic, _ => []);
        lock (handlers)
        {
            handlers.Add(handler);
        }

        return new Subscription(() =>
        {
            lock (handlers)
            {
                handlers.Remove(handler);
            }
        });
    }

    public async Task PublishAsync(string topic, EventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        envelope.Topic = topic;
        Published.Enqueue((topic, envelope));

        if (!_subscribers.TryGetValue(topic, out var handlers))
        {
            return;
        }

        Func<EventEnvelope, CancellationToken, Task>[] snapshot;
        lock (handlers)
        {
            snapshot = handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            await handler(envelope, cancellationToken);
        }
    }

    public Task PublishRawAsync(
        string topic,
        string key,
        string payload,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        var envelope = EventSerializer.Deserialize(payload);
        if (envelope is null)
        {
            _logger?.LogWarning("In-memory bus received an unparsable payload for {Topic}", topic);
            return Task.CompletedTask;
        }

        return PublishAsync(topic, envelope, cancellationToken);
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
