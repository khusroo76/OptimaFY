using Elsa.Workflows.Runtime;
using Elsa.Workflows.Runtime.Requests;
using Microsoft.Extensions.Logging;

namespace OptimaFY.Core.Workflows;

/// <summary>
/// Dispatches Elsa workflow definitions. Dispatch is fire-and-forget by design: the outbox and the
/// case tables stay the source of truth, Elsa only drives timing and escalation.
/// </summary>
public sealed class ElsaWorkflowOrchestrator : IWorkflowOrchestrator
{
    private readonly IWorkflowDispatcher _dispatcher;
    private readonly ILogger<ElsaWorkflowOrchestrator> _logger;

    public ElsaWorkflowOrchestrator(
        IWorkflowDispatcher dispatcher,
        ILogger<ElsaWorkflowOrchestrator> logger)
    {
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public bool IsEnabled => true;

    public async Task<string?> StartAsync(
        string definitionId,
        IReadOnlyDictionary<string, object>? input = null,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        var request = new DispatchWorkflowDefinitionRequest(definitionId)
        {
            InstanceId = Guid.NewGuid().ToString("N"),
            CorrelationId = correlationId,
            Input = input is null ? null : new Dictionary<string, object>(input),
        };

        var response = await _dispatcher.DispatchAsync(
            request, new DispatchWorkflowOptions(), cancellationToken);

        if (!response.Succeeded)
        {
            _logger.LogWarning(
                "Workflow {DefinitionId} for correlation {CorrelationId} was not dispatched: {Fault}",
                definitionId, correlationId, response.Fault?.ToString() ?? "unknown fault");
            return null;
        }

        _logger.LogInformation(
            "Workflow {DefinitionId} dispatched as instance {InstanceId} for correlation {CorrelationId}",
            definitionId, request.InstanceId, correlationId);

        return request.InstanceId;
    }
}
