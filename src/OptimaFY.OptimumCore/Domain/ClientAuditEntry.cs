namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// One line of a client's onboarding log. This is the second audit trail (decision 7): the platform-wide
/// <see cref="UserAuditEntry"/> table answers "what did this member of staff do?", while this table answers
/// "what happened to this client, in order, and under which configuration version?". They are separate on
/// purpose - a client's history must survive a staff member leaving, must be readable by the key account
/// manager, and is filtered by client rather than by actor.
/// </summary>
public sealed class ClientAuditEntry
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>What happened, from <see cref="ClientAuditActions"/>. Stable: the UI filters on it.</summary>
    public string Action { get; private set; } = string.Empty;

    /// <summary>Which kind of thing changed: <c>client</c>, <c>package</c>, <c>check</c>, <c>caseflow</c>, <c>price</c>.</summary>
    public string EntityType { get; private set; } = string.Empty;

    /// <summary>The id or code of the row that changed, when there is one.</summary>
    public string? EntityId { get; private set; }

    /// <summary>What the row was called at the time, so a later rename does not rewrite history.</summary>
    public string? EntityLabel { get; private set; }

    /// <summary>The client configuration version this change produced or applied to.</summary>
    public int ConfigurationVersion { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>The before/after payload, when the change is worth diffing. Optional.</summary>
    public string? DetailJson { get; private set; }

    public Guid? ActorAgentId { get; private set; }

    public string ActorName { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public static ClientAuditEntry Record(
        Guid clientId,
        string action,
        string entityType,
        string summary,
        string actorName,
        DateTimeOffset now,
        int configurationVersion = 0,
        string? entityId = null,
        string? entityLabel = null,
        string? detailJson = null,
        Guid? actorAgentId = null) => new()
    {
        ClientId = clientId,
        Action = action,
        EntityType = entityType,
        EntityId = Optional(entityId),
        EntityLabel = Optional(entityLabel),
        ConfigurationVersion = configurationVersion,
        Summary = summary.Trim(),
        DetailJson = Optional(detailJson),
        ActorAgentId = actorAgentId,
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "system" : actorName,
        OccurredAt = now,
    };

    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The vocabulary of <see cref="ClientAuditEntry.Action"/>. Add, never rename: it is API contract.</summary>
public static class ClientAuditActions
{
    public const string ClientCreated = "client.created";
    public const string ClientUpdated = "client.updated";
    public const string ClientCountryChanged = "client.country-changed";

    public const string OnboardingSubmitted = "onboarding.submitted";
    public const string OnboardingResubmitted = "onboarding.resubmitted";
    public const string OnboardingApproved = "onboarding.approved";
    public const string OnboardingRejected = "onboarding.rejected";
    public const string OnboardingPublished = "onboarding.published";

    public const string CaseflowBound = "caseflow.bound";

    public const string CheckAdded = "check.added";
    public const string CheckAuthored = "check.authored";
    public const string CheckUpdated = "check.updated";
    public const string CheckRetired = "check.retired";

    public const string PackageAuthored = "package.authored";
    public const string PackageUpdated = "package.updated";
    public const string PackageChecksUpdated = "package.checks-updated";
    public const string PackageRetired = "package.retired";

    public const string PriceSet = "price.set";
    public const string PriceRemoved = "price.removed";

    public const string PersonalDataAdded = "personaldata.added";
    public const string PersonalDataUpdated = "personaldata.updated";
    public const string PersonalDataRetired = "personaldata.retired";

    /// <summary>The client's TAT agreement was set or replaced (a commercial promise, versioned with the rest).</summary>
    public const string TatUpdated = "tat.updated";

    /// <summary>The client's TAT agreement was withdrawn; the house baseline applies again.</summary>
    public const string TatReset = "tat.reset";
}

/// <summary>The entity types <see cref="ClientAuditEntry.EntityType"/> carries.</summary>
public static class ClientAuditEntityTypes
{
    public const string Client = "client";
    public const string Onboarding = "onboarding";
    public const string Caseflow = "caseflow";
    public const string Check = "check";
    public const string Package = "package";
    public const string Price = "price";
    public const string PersonalData = "personal-data";
    public const string Tat = "tat";
}
