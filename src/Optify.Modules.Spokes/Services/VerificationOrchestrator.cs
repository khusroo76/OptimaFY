

using Optify.Modules.Case.Services;

namespace Optify.Modules.Spokes.Services;

/// <summary>
/// Connects per-item completion to case-level advancement. When every check
/// item is terminal, this advances the case from Verification to Reporting,
/// attaching the aggregated result.
/// </summary>
public sealed class VerificationOrchestrator
{
    private readonly CaseProgressService _progress;
    private readonly CaseTransitionService _caseTransition;

    /// <summary>Initializes a new instance.</summary>
    public VerificationOrchestrator(
        CaseProgressService progress,
        CaseTransitionService caseTransition)
    {
        _progress = progress;
        _caseTransition = caseTransition;
    }

    /// <summary>
    /// Evaluates whether the case can advance to Reporting. Safe to call
    /// after every check-item transition; performs no work while items are pending.
    /// </summary>
    /// <param name="caseId">The case to evaluate.</param>
    /// <param name="triggeredBy">Actor identity for audit.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task EvaluateAsync(Guid caseId, string triggeredBy, CancellationToken ct = default)
    {
        var p = await _progress.GetAsync(caseId, ct);
        if (!p.AllDone) return;

        await _caseTransition.FinalizeVerificationAsync(
            caseId,
            p.AggregateResult,
            triggeredBy,
            reason: "All verification checks completed",
            ct);
    }
}