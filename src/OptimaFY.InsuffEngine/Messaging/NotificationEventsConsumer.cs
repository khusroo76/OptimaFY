using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;
using OptimaFY.InsuffEngine.Application;
using OptimaFY.InsuffEngine.Messaging;
using OptimaFY.InsuffEngine.Persistence;

namespace OptimaFY.InsuffEngine.Messaging;

/// <summary>Mirror of the NotificationEngine status values (same numbers, no shared assembly).</summary>
public enum NotificationStatusMirror : byte
{
    Pending = 1,
    Sent = 2,
    Failed = 3,
    Abandoned = 4,
}

/// <summary>Mirror of <c>notification.sent</c> / <c>notification.failed</c> published on fy.notification.events.</summary>
public sealed record NotificationOutcomeEvent(
    Guid NotificationId,
    Guid? CaseId,
    string Recipient,
    string TemplateKey,
    byte Channel,
    NotificationStatusMirror Status,
    int Attempts,
    string? ProviderMessageId,
    string? Error,
    Guid? TemplateId = null);

/// <summary>
/// Closes the follow-up loop: the Communication module reports what happened to a message, and the outcome
/// is written onto the follow-up log — delivered becomes "performed — sent", an abandoned message becomes a
/// delivery failure. Either way the next attempt is scheduled, so a bounced email never stalls the plan.
/// </summary>
public sealed class NotificationEventsConsumer : KafkaConsumerBase<InsuffDbContext>
{
    private readonly ILogger<NotificationEventsConsumer> _logger;

    public NotificationEventsConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<NotificationEventsConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger) => _logger = logger;

    protected override string ConsumerGroupName => ConsumerGroups.InsuffNotifications;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.NotificationEvents];

    protected override async Task HandleAsync(
        InsuffDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (envelope.EventType is not (EventTypes.NotificationSent or EventTypes.NotificationFailed))
        {
            return;
        }

        // A first failure is retryable inside the communication module; only an abandoned message is an
        // outcome for the plan. Recording a transient failure would burn an attempt for nothing.
        if (envelope.PayloadAs<NotificationOutcomeEvent>() is { Status: NotificationStatusMirror.Failed } transient)
        {
            _logger.LogInformation(
                "Follow-up message {NotificationId} ({Template}) is waiting for a retry; not an outcome yet",
                transient.NotificationId, transient.TemplateKey);

            return;
        }

        if (!TryReadOutcome(envelope, out var outcome, out var attemptNumber))
        {
            // Not one of our follow-ups (a case acknowledgement, a dispatch notice...) or a message with no case.
            return;
        }

        var service = ScopedServices.GetRequiredService<InsufficiencyService>();

        // TryReadOutcome already rejected a message that carries no case; GetValueOrDefault keeps the
        // compiler honest without a null-forgiving operator on a nullable value type.
        var caseId = outcome.CaseId.GetValueOrDefault();

        var recorded = await service.RecordNotificationOutcomeAsync(
            caseId,
            attemptNumber,
            outcome.NotificationId,
            outcome.Status == NotificationStatusMirror.Sent,
            outcome.ProviderMessageId,
            outcome.Error,
            cancellationToken);

        if (!recorded)
        {
            _logger.LogDebug(
                "Notification {NotificationId} for attempt {Attempt} of case {CaseId} did not change the follow-up log",
                outcome.NotificationId, attemptNumber, caseId);
        }
    }

    /// <summary>
    /// Reads a follow-up outcome out of an event: the message must belong to a case, name one of our attempt
    /// templates, and be final (delivered or abandoned) — a transient failure is not an outcome.
    /// </summary>
    public static bool TryReadOutcome(
        EventEnvelope envelope,
        out NotificationOutcomeEvent outcome,
        out int attemptNumber)
    {
        outcome = null!;
        attemptNumber = 0;

        if (envelope.EventType is not (EventTypes.NotificationSent or EventTypes.NotificationFailed))
        {
            return false;
        }

        if (envelope.PayloadAs<NotificationOutcomeEvent>() is not { } payload)
        {
            return false;
        }

        if (payload.CaseId is null || payload.CaseId == Guid.Empty)
        {
            return false;
        }

        if (payload.Status == NotificationStatusMirror.Failed)
        {
            return false;
        }

        if (!TryAttemptNumber(payload.TemplateKey, out attemptNumber))
        {
            return false;
        }

        outcome = payload;

        return true;
    }

    /// <summary>Reads the attempt number out of "insufficiency.attempt-N".</summary>
    public static bool TryAttemptNumber(string? templateKey, out int attemptNumber)
    {
        attemptNumber = 0;

        const string prefix = "insufficiency.attempt-";

        if (templateKey is null || !templateKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Parse into a local first: an out parameter that fails the range check would leak "8" to the caller.
        if (!int.TryParse(templateKey[prefix.Length..], out var number) || number is < 1 or > 7)
        {
            return false;
        }

        attemptNumber = number;

        return true;
    }
}
