using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OptimaFY.Core.Messaging;

namespace OptimaFY.Core.Persistence;

/// <summary>
/// Base context for every OptimaFY service: adds the outbox/inbox tables and the
/// <see cref="Enqueue"/> helper. Derived contexts MUST call <c>base.OnModelCreating</c>.
/// One database per service - no cross-service navigation properties, no shared tables.
/// </summary>
public abstract class ServiceDbContext : DbContext
{
    protected ServiceDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    /// <summary>Adds an event to the outbox. It is published only when the surrounding transaction commits.</summary>
    public void Enqueue(string topic, EventEnvelope envelope)
    {
        OutboxMessages.Add(new OutboxMessage
        {
            Id = envelope.EventId,
            Topic = topic,
            EventType = envelope.EventType,
            Key = envelope.CaseId?.ToString() ?? envelope.EventId.ToString(),
            Payload = EventSerializer.Serialize(envelope),
            OccurredAt = envelope.OccurredAt,
            CreatedAt = DateTimeOffset.UtcNow,
        });
    }

    public void Enqueue(
        string topic,
        string eventType,
        object payload,
        DateTimeOffset occurredAt,
        EventContext context,
        Guid? caseId = null,
        int version = 1) =>
        Enqueue(topic, EventEnvelopeFactory.Create(eventType, payload, occurredAt, context, caseId, version));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyOutboxModel();
    }

    public Task<bool> IsProcessedAsync(Guid eventId, string consumer, CancellationToken cancellationToken = default) =>
        InboxMessages.AnyAsync(m => m.EventId == eventId && m.Consumer == consumer, cancellationToken);

    public void MarkProcessed(EventEnvelope envelope, string consumer, DateTimeOffset at) =>
        InboxMessages.Add(new InboxMessage
        {
            EventId = envelope.EventId,
            Consumer = consumer,
            EventType = envelope.EventType,
            ProcessedAt = at,
        });
}

public static class OutboxModelExtensions
{
    public static void ApplyOutboxModel(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(ConfigureOutbox);
        modelBuilder.Entity<InboxMessage>(ConfigureInbox);
    }

    private static void ConfigureOutbox(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Topic).HasMaxLength(200).IsRequired();
        builder.Property(message => message.EventType).HasMaxLength(200).IsRequired();
        builder.Property(message => message.Key).HasMaxLength(100);
        builder.Property(message => message.Payload).IsRequired();
        builder.Property(message => message.LastError).HasMaxLength(2000);
        builder.HasIndex(message => new { message.ProcessedAt, message.CreatedAt });
    }

    private static void ConfigureInbox(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("InboxMessages");
        builder.HasKey(message => new { message.EventId, message.Consumer });
        builder.Property(message => message.Consumer).HasMaxLength(100);
        builder.Property(message => message.EventType).HasMaxLength(200);
        builder.HasIndex(message => message.ProcessedAt);
    }
}
