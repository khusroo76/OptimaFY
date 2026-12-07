using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseEngine.Messaging;

/// <summary>
/// Payload published by SpokeEngine on fy.spoke.events. The check code is the identity; the legacy
/// three-value <c>spoke</c> enum is still read so an event produced before check codes existed is not
/// dropped on a rolling deploy.
/// </summary>
public sealed record SpokeResultEvent(
    Guid CaseId,
    SpokeStage Stage,
    SpokeStatusId Status,
    CheckResult Result,
    string? Reason,
    string? CheckCode = null,
    string? Family = null,
    SpokeType? Spoke = null)
{
    /// <summary>The check this event belongs to: the code when present, otherwise the legacy enum's family.</summary>
    public string? ResolveCheckCode() =>
        !string.IsNullOrWhiteSpace(CheckCode)
            ? CheckCode!.Trim()
            : Spoke is { } legacy
                ? CheckFamily.FromSpokeType(legacy).ToUpperInvariant()
                : null;
}

/// <summary>
/// Projects spoke events onto the case aggregate. The inbox row, the projection and the
/// aggregation event are written in one SaveChanges, so a redelivery cannot double-count.
/// </summary>
public sealed class SpokeEventsConsumer : KafkaConsumerBase<CaseDbContext>
{
    public const string Name = "case-spokes";

    public SpokeEventsConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<SpokeEventsConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Case;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.SpokeEvents];

    protected override async Task HandleAsync(
        CaseDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var payload = envelope.PayloadAs<SpokeResultEvent>();

        if (payload is null || payload.CaseId == Guid.Empty)
        {
            return;
        }

        var checkCode = payload.ResolveCheckCode();

        if (checkCode is null)
        {
            return;
        }

        var file = await dbContext.Cases
            .Include(item => item.Checks)
            .FirstOrDefaultAsync(item => item.Id == payload.CaseId, cancellationToken);

        if (file is null)
        {
            // The case is gone or never existed; dropping the event is correct, the inbox row
            // prevents an infinite redelivery loop.
            return;
        }

        var now = DateTimeOffset.UtcNow;

        switch (envelope.EventType)
        {
            case EventTypes.SpokeMlrGap:
                file.RecordCheckMlrGap(checkCode, payload.Reason ?? "MRL gap", now);
                break;

            case EventTypes.SpokeCompleted:
                file.RecordCheckResult(checkCode, payload.Result, now);
                break;

            case EventTypes.SpokeMlrMet:
            case EventTypes.SpokeCorrectionsApplied:
                file.RecordCheckProgress(checkCode, payload.Status, now);
                break;
        }

        foreach (var pending in file.PendingEvents.ToArray())
        {
            dbContext.Enqueue(pending.Topic, pending.EventType, pending.Payload, now,
                new EventContext(envelope.CorrelationId, envelope.EventId, envelope.ActorId, envelope.ActorRole),
                file.Id);
        }

        file.ClearPendingEvents();
    }
}
