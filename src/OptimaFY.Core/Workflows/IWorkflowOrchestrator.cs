namespace OptimaFY.Core.Workflows;

/// <summary>
/// Thin seam between the services and the BPM engine so domain code never references Elsa
/// directly (and tests can run without it).
/// </summary>
public interface IWorkflowOrchestrator
{
    bool IsEnabled { get; }

    /// <summary>Starts a definition; returns the workflow instance id, or null when disabled.</summary>
    Task<string?> StartAsync(
        string definitionId,
        IReadOnlyDictionary<string, object>? input = null,
        string? correlationId = null,
        CancellationToken cancellationToken = default);
}

public sealed class NoOpWorkflowOrchestrator : IWorkflowOrchestrator
{
    public bool IsEnabled => false;

    public Task<string?> StartAsync(
        string definitionId,
        IReadOnlyDictionary<string, object>? input = null,
        string? correlationId = null,
        CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
}
