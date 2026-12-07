using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Messaging;

/// <summary>
/// Feeds the caseload ledger from the case lifecycle: assignment and reassignment open or move a
/// case, finalisation closes it. Every other event on the topic is ignored, and the inbox makes a
/// re-delivery a no-op.
/// </summary>
public sealed class CaseEventsConsumer : KafkaConsumerBase<OptimumCoreDbContext>
{
    public CaseEventsConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<CaseEventsConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Core;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.CaseEvents];

    protected override async Task HandleAsync(
        OptimumCoreDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var tracker = ScopedServices.GetRequiredService<CaseloadTracker>();

        switch (envelope.EventType)
        {
            case EventTypes.CaseAssigned:
            case EventTypes.CaseReassigned:
                var assigned = envelope.PayloadAs<CaseAssignedEvent>();

                if (assigned is not null)
                {
                    await tracker.AssignAsync(
                        assigned.CaseId, assigned.PreviousAgentId, assigned.AgentId,
                        assigned.AssignedAt, cancellationToken);
                }

                break;

            case EventTypes.CaseFinalised:
                var closed = envelope.PayloadAs<CaseClosedEvent>();

                if (closed is not null)
                {
                    await tracker.CloseAsync(closed.CaseId, closed.ClosedAt, cancellationToken);
                }

                break;

            // A client deactivation closes its in-flight cases; they leave the caseload exactly as a
            // finalisation does, otherwise the agent's counter would keep counting a case nobody owns.
            case EventTypes.CaseCancelled:
                var cancelled = envelope.PayloadAs<CaseCancelledEvent>();

                if (cancelled is not null)
                {
                    await tracker.CloseAsync(cancelled.CaseId, cancelled.CancelledAt, cancellationToken);
                }

                break;
        }
    }
}
