using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Messaging;
using OptimaFY.InsuffEngine.Application;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Persistence;

namespace OptimaFY.InsuffEngine.Messaging;

/// <summary>
/// Opens an insufficiency when the case owner raises one, and records the applicant's response
/// when corrections arrive. Both are idempotent thanks to the inbox table.
/// </summary>
public sealed class CaseEventsConsumer : KafkaConsumerBase<InsuffDbContext>
{
    public CaseEventsConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<CaseEventsConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Insuff;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.CaseEvents];

    protected override async Task HandleAsync(
        InsuffDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var service = ScopedServices.GetRequiredService<InsufficiencyService>();

        switch (envelope.EventType)
        {
            case EventTypes.CaseInsufficiencyMarked:
                var raised = envelope.PayloadAs<CaseInsufficiencyMarkedEvent>();

                if (raised is null || raised.CaseId == Guid.Empty)
                {
                    return;
                }

                await service.RaiseAsync(
                    raised.CaseId,
                    ReferenceFor(raised.CaseId),
                    InsufficiencyType.MissingDocumentAndData,
                    raised.Reason,
                    raised.CustomerId,
                    new FollowUpContact(
                        raised.ApplicantEmail, raised.ApplicantPhone, raised.Locale, raised.ApplicantName),
                    raised.OwnerAgentId,
                    "case-engine",
                    cancellationToken);

                break;

            case EventTypes.CaseCorrectionsSubmitted:
                var caseId = envelope.CaseId ?? Guid.Empty;

                if (caseId == Guid.Empty)
                {
                    return;
                }

                var open = await dbContext.Insufficiencies
                    .Where(item => item.CaseId == caseId && item.ResolvedAt == null)
                    .Select(item => item.Id)
                    .ToArrayAsync(cancellationToken);

                foreach (var insufficiencyId in open)
                {
                    await service.RecordResponseIfOpenAsync(
                        insufficiencyId, "applicant", cancellationToken);
                }

                break;

            case EventTypes.CaseCorrectionsRejected:
                var rejectedCaseId = envelope.CaseId ?? Guid.Empty;

                if (rejectedCaseId == Guid.Empty)
                {
                    return;
                }

                var paused = await dbContext.Insufficiencies
                    .Where(item => item.CaseId == rejectedCaseId && item.ResolvedAt == null)
                    .Select(item => item.Id)
                    .ToArrayAsync(cancellationToken);

                var rejection = envelope.PayloadAs<CaseCorrectionsEvent>();

                foreach (var insufficiencyId in paused)
                {
                    // The applicant is asked to fix the gap again: the clock resumes with the time left.
                    await service.ResumeIfPausedAsync(
                        insufficiencyId, rejection?.Reason, "case-engine", cancellationToken);
                }

                break;
        }
    }

    private static string ReferenceFor(Guid caseId) => $"CASE-{caseId.ToString("N")[..8].ToUpperInvariant()}";
}
