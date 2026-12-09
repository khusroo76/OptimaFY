using System.Text.Json;
using System.Text.Json.Serialization;
using OptimaFY.Core.Domain.Sla;

namespace OptimaFY.Core.Messaging;

/// <summary>
/// Every Kafka message is an envelope. Payloads are versioned per event type
/// ("case.insufficiency-marked" v1); consumers must tolerate unknown fields.
/// </summary>
public sealed class EventEnvelope
{
    public Guid EventId { get; init; } = Guid.NewGuid();

    public string EventType { get; init; } = string.Empty;

    public int Version { get; init; } = 1;

    public DateTimeOffset OccurredAt { get; init; }

    public Guid? CaseId { get; init; }

    public string? CorrelationId { get; init; }

    public Guid? CausationId { get; init; }

    public string? ActorId { get; init; }

    public string? ActorRole { get; init; }

    public JsonElement Payload { get; init; }

    /// <summary>Set by the consumer host; never serialized.</summary>
    [JsonIgnore]
    public string? Topic { get; set; }

    public T? PayloadAs<T>() =>
        Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? default
            : Payload.Deserialize<T>(EventSerializer.Options);
}

public sealed record EventContext(
    string? CorrelationId = null,
    Guid? CausationId = null,
    string? ActorId = null,
    string? ActorRole = null)
{
    public static readonly EventContext System = new(ActorId: "optima-fy", ActorRole: "System");
}

public static class EventEnvelopeFactory
{
    public static EventEnvelope Create(
        string eventType,
        object payload,
        DateTimeOffset occurredAt,
        EventContext context,
        Guid? caseId = null,
        int version = 1) => new()
    {
        EventId = Guid.NewGuid(),
        EventType = eventType,
        Version = version,
        OccurredAt = occurredAt,
        CaseId = caseId,
        CorrelationId = context.CorrelationId,
        CausationId = context.CausationId,
        ActorId = context.ActorId,
        ActorRole = context.ActorRole,
        Payload = JsonSerializer.SerializeToElement(payload, EventSerializer.Options),
    };
}

public static class EventSerializer
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new WorkingWeekJsonConverter() },
    };

    public static string Serialize(EventEnvelope envelope) => JsonSerializer.Serialize(envelope, Options);

    public static EventEnvelope? Deserialize(string json) =>
        JsonSerializer.Deserialize<EventEnvelope>(json, Options);
}
