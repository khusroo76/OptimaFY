namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The workflow a client runs: a frozen copy of one published global definition version.
/// The copy is the isolation mechanism - editing the global definition tomorrow cannot change what a
/// client runs today, and two clients on the same source version are still two independent rows.
/// </summary>
public sealed class ClientCaseflow
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>Global definition this copy came from, e.g. <c>optimafy-case-lifecycle</c>.</summary>
    public string SourceDefinitionId { get; private set; } = string.Empty;

    public int SourceVersion { get; private set; }

    /// <summary>The frozen workflow JSON. Never re-read from the global table after adoption.</summary>
    public string WorkflowJson { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public ConfigurationStatus Status { get; private set; } = ConfigurationStatus.Active;

    public DateTimeOffset EffectiveFrom { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ClientCaseflow Adopt(
        Guid clientId,
        string sourceDefinitionId,
        int sourceVersion,
        string workflowJson,
        string description,
        string createdBy,
        DateTimeOffset now) => new()
    {
        ClientId = clientId,
        SourceDefinitionId = (sourceDefinitionId ?? string.Empty).Trim(),
        SourceVersion = sourceVersion,
        WorkflowJson = workflowJson,
        Description = (description ?? string.Empty).Trim(),
        Status = ConfigurationStatus.Active,
        EffectiveFrom = now,
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    /// <summary>The row is replaced by a fresh copy; this one keeps its JSON and is only marked retired.</summary>
    public void Retire(DateTimeOffset now)
    {
        Status = ConfigurationStatus.Retired;
        RetiredAt = now;
    }
}
