namespace OptimaFY.Core.Workflows;

/// <summary>
/// Which workflow definition a client runs, and from when.
///
/// The definition itself lives in <c>OptimaWF_DB</c> under the client's tenant; this row is the
/// business fact that binds the two, so it lives with the rest of the client's configuration in
/// CaseEngine's database. One row per client — the <em>current</em> binding. A case that already
/// started keeps running the version Elsa recorded on its instance, so replacing this row never
/// re-points work in flight.
/// </summary>
public sealed class WorkflowBinding
{
    /// <summary>Client id, which is also the Elsa tenant id the definition is stored under.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Definition id, e.g. <c>optimafy-case-lifecycle</c>.</summary>
    public string DefinitionId { get; set; } = string.Empty;

    /// <summary>Version of the definition this client runs.</summary>
    public int Version { get; set; }

    /// <summary>When this binding takes effect; cases dispatched after it run <see cref="Version"/>.</summary>
    public DateTimeOffset EffectiveFrom { get; set; }

    /// <summary>When the row was last written. Audit only — never used to resolve a version.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
