using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.CaseSlaEngine.Application;
using OptimaFY.CaseSlaEngine.Persistence;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseSlaEngine.Messaging;

/// <summary>Mirror of the CaseEngine insufficiency payload (same JSON shape).</summary>
public sealed record CaseInsufficiencyMarkedEvent(
    Guid CaseId,
    string Reason,
    string? OwnerAgentId,
    DateTimeOffset RaisedAt,
    string? CustomerId = null);

/// <summary>Mirror of <c>case.activated</c>: the client the case belongs to rides along so the clock can be pinned.</summary>
public sealed record CaseActivatedEvent(
    Guid CaseId,
    string? OwnerAgentId,
    DateTimeOffset ActivatedAt,
    string? CustomerId = null);

/// <summary>Mirror of <c>case.status-changed</c>: the stage is what the pause rules are written against.</summary>
public sealed record CaseStatusChangedEvent(
    Guid CaseId,
    CaseStage From,
    CaseStage To,
    CaseStatusId Status,
    int PortalStatus,
    DateTimeOffset ChangedAt);

/// <summary>
/// Drives the clocks from the case lifecycle. There is no per-event pause logic any more: the consumer
/// forwards the stage the case reached and every clock applies <em>its own</em> rule
/// (<see cref="TatClockRule.PauseStages"/>), so a customer can negotiate which stages stop which clock.
/// <para>
/// The two events that used to be wrong are fixed here: an accepted correction <b>closes the insufficiency
/// clock and resumes the case clock</b> (it used to close both, which killed the case measurement halfway
/// through the file), and a sufficiency event followed by another insufficiency <b>reopens</b> the case clock
/// with the remainder instead of leaving a dead row behind.
/// </para>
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
            {
                var activated = envelope.PayloadAs<CaseActivatedEvent>();

                await service.StartAsync(
                    caseId, reference, SlaKind.Validation, activated?.CustomerId, cancellationToken);

                break;
            }

            case EventTypes.CaseInsufficiencyMarked:
            {
                var marked = envelope.PayloadAs<CaseInsufficiencyMarkedEvent>();

                // The case clock already exists (activation started it); starting it again is idempotent, which
                // keeps a case whose activation event was never delivered measured anyway.
                await service.StartAsync(caseId, reference, SlaKind.Validation, marked?.CustomerId, cancellationToken);
                await service.ApplyStageAsync(caseId, CaseStage.Pending, cancellationToken);
                await service.StartAsync(caseId, reference, SlaKind.Insufficiency, marked?.CustomerId, cancellationToken);

                break;
            }

            // Corrections submitted: the applicant is done, we are working. The case clock runs, the
            // insufficiency clock stops - both decided by the rules, not by this switch.
            case EventTypes.CaseCorrectionsSubmitted:
                await service.ApplyStageAsync(caseId, CaseStage.UnderReview, cancellationToken);

                break;

            // Corrections rejected: back to the applicant, so the insufficiency clock resumes with exactly
            // the time it had left and the case clock stops again.
            case EventTypes.CaseCorrectionsRejected:
                await service.ApplyStageAsync(caseId, CaseStage.Pending, cancellationToken);

                break;

            // Accepted: the applicant's window is over for good. The case clock keeps running - the desk
            // still owes the report - which is the whole point of having two clocks.
            case EventTypes.CaseCorrectionsAccepted:
            case EventTypes.CaseMarkedSufficient:
                await service.CloseAsync(caseId, SlaKind.Insufficiency, cancellationToken);
                await service.ApplyStageAsync(caseId, CaseStage.Sufficient, cancellationToken);

                break;

            case EventTypes.CaseFinalised:
            case EventTypes.CaseHandedToQa:
            case EventTypes.CaseCancelled:
                await service.CloseAsync(caseId, cancellationToken);

                break;

            case EventTypes.CaseStatusChanged:
            {
                var changed = envelope.PayloadAs<CaseStatusChangedEvent>();

                if (changed is null)
                {
                    break;
                }

                await service.ApplyStageAsync(caseId, changed.To, cancellationToken);
                await service.EvaluateAllAsync(caseId, cancellationToken);

                break;
            }
        }
    }
}
