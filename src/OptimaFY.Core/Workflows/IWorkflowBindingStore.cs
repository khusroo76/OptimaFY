namespace OptimaFY.Core.Workflows;

/// <summary>
/// Resolves the client → workflow definition binding. CaseEngine is the only writer; the engine and the
/// designer BFF read it, so dispatch never has to guess which definition a client runs.
/// </summary>
public interface IWorkflowBindingStore
{
    /// <summary>The binding a client dispatches under, or null when the client has none yet.</summary>
    Task<WorkflowBinding?> GetAsync(string clientId, CancellationToken cancellationToken = default);

    /// <summary>Every binding, ordered by client — what the designer's client list is built from.</summary>
    Task<IReadOnlyList<WorkflowBinding>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Points a client at a definition version from <paramref name="effectiveFrom"/> on, replacing the
    /// previous binding. Work already in flight keeps the version Elsa recorded on its instance.
    /// </summary>
    Task<WorkflowBinding> BindAsync(
        string clientId,
        string definitionId,
        int version,
        DateTimeOffset effectiveFrom,
        CancellationToken cancellationToken = default);
}
