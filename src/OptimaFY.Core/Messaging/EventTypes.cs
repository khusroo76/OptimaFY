namespace OptimaFY.Core.Messaging;

/// <summary>Stable event type names. Never rename a published event type, add a new version instead.</summary>
public static class EventTypes
{
    // Case lifecycle (fy.case.events)
    public const string CaseSubmitted = "case.submitted";
    public const string CaseActivated = "case.activated";
    public const string CaseAssigned = "case.assigned";
    public const string CaseReassigned = "case.reassigned";
    public const string CaseChecksStarted = "case.checks-started";
    public const string CaseSpokeUpdated = "case.spoke-updated";
    public const string CaseAggregationCompleted = "case.aggregation-completed";
    public const string CaseInsufficiencyMarked = "case.insufficiency-marked";
    public const string CaseCorrectionsSubmitted = "case.corrections-submitted";
    public const string CaseCorrectionsRejected = "case.corrections-rejected";
    public const string CaseCorrectionsAccepted = "case.corrections-accepted";
    public const string CaseMarkedSufficient = "case.marked-sufficient";
    public const string CaseSentToCsg = "case.sent-to-csg";
    public const string CaseHandedToQa = "case.handed-to-qa";
    public const string CaseStatusChanged = "case.status-changed";

    // Hub & spoke (fy.spoke.events)
    public const string SpokesStarted = "spoke.checks-started";
    public const string SpokeMlrGap = "spoke.mlr-gap";
    public const string SpokeMlrMet = "spoke.mlr-met";
    public const string SpokeCorrectionsApplied = "spoke.corrections-applied";
    public const string SpokeCompleted = "spoke.completed";

    // Insufficiency (fy.insuff.events)
    public const string InsufficiencyRaised = "insuff.raised";
    public const string InsufficiencyStatusChanged = "insuff.status-changed";
    public const string InsufficiencyAttemptScheduled = "insuff.attempt-scheduled";
    public const string InsufficiencyAttemptDue = "insuff.attempt-due";
    public const string InsufficiencyAttemptRecorded = "insuff.attempt-recorded";
    public const string InsufficiencySlaBandChanged = "insuff.sla-band-changed";
    public const string InsufficiencyWindowExpired = "insuff.window-expired";
    public const string InsufficiencyResolved = "insuff.resolved";
    public const string InsufficiencyReturned = "insuff.returned";
    public const string InsufficiencyUnsuccessful = "insuff.fulfilment-unsuccessful";
    public const string InsufficiencyHandedToQa = "insuff.handed-to-qa";

    // SLA (fy.sla.events)
    public const string SlaStarted = "sla.started";
    public const string SlaPaused = "sla.paused";
    public const string SlaResumed = "sla.resumed";
    public const string SlaBandChanged = "sla.band-changed";
    public const string SlaBreached = "sla.breached";
    public const string SlaClosed = "sla.closed";

    // Notification (fy.notification.commands / fy.notification.events)
    public const string NotificationRequested = "notification.requested";
    public const string NotificationSent = "notification.sent";
    public const string NotificationFailed = "notification.failed";
    public const string NotificationDelivered = "notification.delivered";

    // Integration (fy.integration.commands / fy.integration.events)
    public const string IntegrationCsgHandoverRequested = "integration.csg-handover-requested";
    public const string IntegrationCsgAcknowledged = "integration.csg-acknowledged";
    public const string IntegrationCsgFailed = "integration.csg-failed";
    public const string IntegrationWhPushRequested = "integration.optimawh-push-requested";
    public const string IntegrationWhPushed = "integration.optimawh-pushed";
    public const string IntegrationWhFailed = "integration.optimawh-failed";

    // Identity (fy.identity.events)
    public const string IdentityAgentUpserted = "identity.agent-upserted";
    public const string IdentityAgentDeactivated = "identity.agent-deactivated";
}

public static class Topics
{
    public const string CaseEvents = "fy.case.events";
    public const string SpokeEvents = "fy.spoke.events";
    public const string SpokeCommands = "fy.spoke.commands";
    public const string InsuffEvents = "fy.insuff.events";
    public const string SlaEvents = "fy.sla.events";
    public const string NotificationCommands = "fy.notification.commands";
    public const string NotificationEvents = "fy.notification.events";
    public const string IntegrationCommands = "fy.integration.commands";
    public const string IntegrationEvents = "fy.integration.events";
    public const string IdentityEvents = "fy.identity.events";

    public static string Dlq(string topic) => $"{topic}.dlq";

    public static readonly IReadOnlyList<string> All =
    [
        CaseEvents, SpokeEvents, SpokeCommands, InsuffEvents, SlaEvents,
        NotificationCommands, NotificationEvents, IntegrationCommands, IntegrationEvents, IdentityEvents,
    ];
}

/// <summary>Consumer groups; one per service per subscribed feed.</summary>
public static class ConsumerGroups
{
    public const string Case = "fy-case";
    public const string Spoke = "fy-spoke";
    public const string Insuff = "fy-insuff";

    /// <summary>The insuff engine's second feed: provider outcomes coming back from the communication module.</summary>
    public const string InsuffNotifications = "fy-insuff-notifications";
    public const string Sla = "fy-sla";
    public const string Notification = "fy-notification";
    public const string Integration = "fy-integration";
    public const string Identity = "fy-identity";
}
