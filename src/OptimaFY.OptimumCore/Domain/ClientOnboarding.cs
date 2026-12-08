namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// Where a client sits in onboarding. It is deliberately a <em>second</em> axis next to
/// <see cref="ClientStatus"/>: <c>ClientStatus</c> answers "may the platform do business with this client
/// at all?" (it is load-bearing: cases, the KAM scope and the client list all read it), while this one
/// answers "has this client's configuration been reviewed and released?". Conflating the two would mean
/// a rejected client looks deactivated, and a deactivated client looks unpublished.
/// </summary>
public enum ClientOnboardingStatus
{
    /// <summary>Being authored. The client exists; nothing may run for it yet.</summary>
    Draft = 1,

    /// <summary>Handed to review. The author can no longer change the configuration.</summary>
    Submitted = 2,

    /// <summary>Review came back with a reason. The author edits and resubmits.</summary>
    Rejected = 3,

    /// <summary>Review passed. Waiting for publication - the last step, and the only one cases obey.</summary>
    Approved = 4,

    /// <summary>Released. A case may now start for this client under the published version.</summary>
    Published = 5,
}

/// <summary>One step of the onboarding ladder, recorded as an immutable row.</summary>
public enum ClientApprovalAction
{
    Submitted = 1,
    Approved = 2,
    Rejected = 3,
    Resubmitted = 4,
    Published = 5,
    Withdrawn = 6,
}

/// <summary>
/// One decision on a client's onboarding record. Rows are never updated or deleted: the review screen,
/// the notification trail and the audit report all read the same history, so a client's path to
/// publication is answerable years later without reconstructing it from the current state.
/// </summary>
public sealed class ClientApproval
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    public ClientApprovalAction Action { get; private set; }

    /// <summary>The client configuration version this decision was taken on.</summary>
    public int ConfigurationVersion { get; private set; }

    /// <summary>Required on a rejection and on nothing else (decision 9: no free-text comments field).</summary>
    public string? Reason { get; private set; }

    public Guid? ActorAgentId { get; private set; }

    public string ActorName { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ClientApproval Record(
        Guid clientId,
        ClientApprovalAction action,
        int configurationVersion,
        string actorName,
        DateTimeOffset now,
        Guid? actorAgentId = null,
        string? reason = null) => new()
    {
        ClientId = clientId,
        Action = action,
        ConfigurationVersion = configurationVersion,
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
        ActorAgentId = actorAgentId,
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "system" : actorName,
        OccurredAt = now,
    };
}

/// <summary>
/// The frozen configuration a client was released under. Publishing writes one row, and the row is what
/// an auditor compares the live configuration against: it holds the exact bytes that were approved, the
/// version they were approved at and who released them.
/// </summary>
public sealed class ClientPublication
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>Monotonic per client: publication 1, 2, 3…</summary>
    public int PublicationNumber { get; private set; }

    /// <summary>The client configuration version that was published.</summary>
    public int ConfigurationVersion { get; private set; }

    /// <summary>The approved configuration, serialised. Never re-derived from the live tables.</summary>
    public string SnapshotJson { get; private set; } = string.Empty;

    /// <summary>SHA-256 of <see cref="SnapshotJson"/>, so two publications can be compared by value.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    public string PublishedBy { get; private set; } = string.Empty;

    public DateTimeOffset PublishedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ClientPublication Capture(
        Guid clientId,
        int publicationNumber,
        int configurationVersion,
        string snapshotJson,
        string fingerprint,
        string publishedBy,
        DateTimeOffset now) => new()
    {
        ClientId = clientId,
        PublicationNumber = publicationNumber,
        ConfigurationVersion = configurationVersion,
        SnapshotJson = snapshotJson,
        Fingerprint = fingerprint,
        PublishedBy = string.IsNullOrWhiteSpace(publishedBy) ? "system" : publishedBy,
        PublishedAt = now,
    };
}
