using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.CaseSlaEngine.Application;
using OptimaFY.CaseSlaEngine.Persistence;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseSlaEngine.Messaging;

/// <summary>Mirror of the CaseEngine insufficiency payload (same JSON shape).</summary>
public sealed record CaseInsufficiencyMarkedEvent(
    Guid CaseId, string Reason, string? OwnerAgentId, DateTimeOffset RaisedAt, string? CustomerId = null);

/// <summary>
/// Drives the clocks from the case lifecycle: validation starts on activation, pauses while an
/// insufficiency is open, and both clocks close when the case leaves the workflow.
/// </summary>
public sealed class CaseEventsConsumer : KafkaConsumerBase<SlaDbContext>
{
    public CaseEventsConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<CaseEventsConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Sla;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.CaseEvents];

    protected override async Task HandleAsync(
        SlaDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var caseId = envelope.CaseId ?? Guid.Empty;

        if (caseId == Guid.Empty)
        {
            return;
        }

        var service = ScopedServices.GetRequiredService<SlaService>();
        var reference = $"CASE-{caseId.ToString("N")[..8].ToUpperInvariant()}";

        switch (envelope.EventType)
        {
            case EventTypes.CaseActivated:
                await service.StartAsync(caseId, reference, SlaKind.Validation, cancellationToken);

                break;

            case EventTypes.CaseInsufficiencyMarked:
                await service.StartAsync(caseId, reference, SlaKind.Validation, cancellationToken);
                await service.PauseAsync(caseId, SlaKind.Validation, cancellationToken);
                await service.StartAsync(caseId, reference, SlaKind.Insufficiency, cancellationToken);

                break;

            case EventTypes.CaseCorrectionsSubmitted:
                await service.PauseAsync(caseId, SlaKind.Insufficiency, cancellationToken);

                break;

            case EventTypes.CaseCorrectionsRejected:
                await service.ResumeAsync(caseId, SlaKind.Insufficiency, cancellationToken);

                break;

            case EventTypes.CaseCorrectionsAccepted:
                await service.CloseAsync(caseId, cancellationToken);

                break;

            case EventTypes.CaseFinalised:
            case EventTypes.CaseHandedToQa:
            case EventTypes.CaseCancelled:
                await service.CloseAsync(caseId, cancellationToken);

                break;

            case EventTypes.CaseStatusChanged:
                await service.EvaluateAsync(caseId, SlaKind.Validation, cancellationToken);

                break;
        }
    }

}
