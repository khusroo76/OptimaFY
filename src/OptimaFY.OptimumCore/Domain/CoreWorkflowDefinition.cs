namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// Lifecycle of a global design definition. Only <see cref="Published"/> versions may be adopted by a
/// client: a draft is an authoring artefact, and a retired version is kept only so that copies taken
/// from it can still be explained.
/// </summary>
public enum DefinitionStatus
{
    Draft = 1,
    Published = 2,
    Retired = 3,
}

/// <summary>
/// A workflow design in the global catalogue: the <em>document</em>, identified by a stable slug.
/// The row is a header; every published immutable body lives in
/// <see cref="CoreWorkflowDefinitionVersion"/>.
/// <para>
/// OptimumCore owns this document. The Elsa <c>WorkflowDefinitions</c> rows on a tenant are a
/// <em>rebuildable projection</em> of it, never hand-edited; the fingerprint stamped on each version
/// is what lets a boot-time health check prove the two agree.
/// </para>
/// </summary>
public sealed class CoreWorkflowDefinition
{
    public const int MaxDefinitionIdLength = 100;

    /// <summary>Stable slug, e.g. <c>optimafy-case-lifecycle</c>. Primary key; never renamed.</summary>
    public string DefinitionId { get; private set; } = string.Empty;

    public string WorkflowName { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public DefinitionStatus Status { get; private set; } = DefinitionStatus.Draft;

    /// <summary>Highest published version. Zero until the first publish.</summary>
    public int CurrentVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CoreWorkflowDefinition Create(
        string definitionId,
        string workflowName,
        string description,
        DateTimeOffset now)
    {
        var id = (definitionId ?? string.Empty).Trim();

        return new CoreWorkflowDefinition
        {
            DefinitionId = id,
            WorkflowName = (workflowName ?? string.Empty).Trim(),
            Description = (description ?? string.Empty).Trim(),
            Status = DefinitionStatus.Draft,
            CreatedAt = now,
        };
    }

    /// <summary>The header follows the newest published version; it is not editable on its own.</summary>
    public void Publish(int version, DateTimeOffset now)
    {
        if (version <= CurrentVersion)
        {
            throw new InvalidOperationException(
                $"Version {version} does not supersede the current version {CurrentVersion}.");
        }

        CurrentVersion = version;
        Status = DefinitionStatus.Published;
        PublishedAt = now;
        UpdatedAt = now;
    }

    public void Describe(string workflowName, string description, DateTimeOffset now)
    {
        WorkflowName = (workflowName ?? string.Empty).Trim();
        Description = (description ?? string.Empty).Trim();
        UpdatedAt = now;
    }

    /// <summary>
    /// Withdraws the design from adoption. Published versions stay on disk - the copies clients took from
    /// them must remain explainable - but nothing may adopt the workflow any more. The caller has already
    /// proved that no in-flight case is still running it.
    /// </summary>
    public void Retire(DateTimeOffset now)
    {
        Status = DefinitionStatus.Retired;
        UpdatedAt = now;
    }
}

/// <summary>
/// One immutable published body of a <see cref="CoreWorkflowDefinition"/>. The pair
/// <c>(DefinitionId, Version)</c> is the primary key, and there is deliberately no update path: a
/// change is a new version, because a client copy that already exists must never move underneath it.
/// </summary>
public sealed class CoreWorkflowDefinitionVersion
{
    public string DefinitionId { get; private set; } = string.Empty;

    public int Version { get; private set; }

    /// <summary>The authored workflow JSON. Served verbatim to the authoring UI and to adopters.</summary>
    public string WorkflowJson { get; private set; } = string.Empty;

    /// <summary>
    /// Stable hash of the canonicalised JSON. CaseEngine compares it against the projection it built,
    /// so a hand-edited Elsa row shows up as a health-check failure instead of silent drift.
    /// </summary>
    public string Fingerprint { get; private set; } = string.Empty;

    /// <summary>Number of activity nodes; a cheap sanity signal the list screen shows.</summary>
    public int ActivityCount { get; private set; }

    public DateTimeOffset PublishedAt { get; private set; }

    public string PublishedBy { get; private set; } = string.Empty;

    public static CoreWorkflowDefinitionVersion Publish(
        string definitionId,
        int version,
        string workflowJson,
        string fingerprint,
        int activityCount,
        DateTimeOffset now,
        string publishedBy) => new()
    {
        DefinitionId = definitionId,
        Version = version,
        WorkflowJson = workflowJson,
        Fingerprint = fingerprint,
        ActivityCount = activityCount,
        PublishedAt = now,
        PublishedBy = string.IsNullOrWhiteSpace(publishedBy) ? "system" : publishedBy,
    };
}
