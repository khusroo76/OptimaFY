using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Workflows;

namespace OptimaFY.CaseEngine.Application;

public sealed partial class CaseService
{
    public async Task<Result<CaseResponse>> AssignAsync(
        Guid caseId,
        string agentId,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var assigned = file.Assign(agentId, _clock.UtcNow);

        if (assigned.IsFailure)
        {
            return Result<CaseResponse>.Fail(assigned.Error!);
        }

        await CommitAsync(file, ActorContext(), cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    /// <summary>Single entry point for every manual stage change; the state machine decides legality.</summary>
    public async Task<Result<CaseResponse>> TransitionAsync(
        Guid caseId,
        CaseTransitionTrigger trigger,
        string? reason,
        CaseActor? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var effectiveActor = actor ?? _currentUser.Actor;

        // Activation is where a case starts under a configuration, so it is where the client is
        // consulted: no configuration, no start.
        CaseConfigurationSnapshot? configuration = null;

        if (trigger == CaseTransitionTrigger.Activate)
        {
            var resolved = await ResolveConfigurationAsync(file, cancellationToken);

            if (resolved.IsFailure)
            {
                return Result<CaseResponse>.Fail(resolved.Error!);
            }

            configuration = resolved.Value;
        }

        var outcome = trigger switch
        {
            CaseTransitionTrigger.Activate => file.Activate(now, configuration),
            CaseTransitionTrigger.MarkInsufficient => file.MarkInsufficient(reason!, effectiveActor, now),
            CaseTransitionTrigger.SubmitCorrections => file.SubmitCorrections(now),
            CaseTransitionTrigger.RejectCorrections => file.RejectCorrections(reason!, effectiveActor, now),
            CaseTransitionTrigger.AcceptCorrections => file.AcceptCorrections(now),
            CaseTransitionTrigger.MarkSufficient => file.MarkSufficient(effectiveActor, now),
            CaseTransitionTrigger.Finalise => file.Finalise(effectiveActor, now),
            CaseTransitionTrigger.HandToQa => file.HandToQa(reason!, effectiveActor, now),
            _ => Result.Fail(ErrorCodes.InvalidTransition, $"Unknown trigger '{trigger}'."),
        };

        if (outcome.IsFailure)
        {
            return Result<CaseResponse>.Fail(outcome.Error!);
        }

        await CommitAsync(file, ActorContext(), cancellationToken);

        if (trigger == CaseTransitionTrigger.Activate)
        {
            await TryStartWorkflowAsync(OptimaFyDefinitions.CaseLifecycle, file, cancellationToken);
        }

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    /// <summary>Consumes a terminal check result and re-runs the aggregation rule.</summary>
    public async Task<Result<CaseResponse>> RecordCheckResultAsync(
        Guid caseId,
        string checkCode,
        CheckResult result,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var recorded = file.RecordCheckResult(checkCode, result, _clock.UtcNow);

        if (recorded.IsFailure)
        {
            return Result<CaseResponse>.Fail(recorded.Error!);
        }

        await CommitAsync(file, EventContext.System, cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<Result<CaseResponse>> RecordCheckMlrGapAsync(
        Guid caseId,
        string checkCode,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var recorded = file.RecordCheckMlrGap(checkCode, reason, _clock.UtcNow);

        if (recorded.IsFailure)
        {
            return Result<CaseResponse>.Fail(recorded.Error!);
        }

        await CommitAsync(file, EventContext.System, cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<Result<CaseResponse>> RecordCheckProgressAsync(
        Guid caseId,
        string checkCode,
        SpokeStatusId status,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var recorded = file.RecordCheckProgress(checkCode, status, _clock.UtcNow);

        if (recorded.IsFailure)
        {
            return Result<CaseResponse>.Fail(recorded.Error!);
        }

        await CommitAsync(file, EventContext.System, cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    private async Task<(CaseFile? File, AppError? Error)> LoadAsync(
        Guid caseId,
        CancellationToken cancellationToken)
    {
        var file = await _db.Cases
            .Include(item => item.Checks)
            .FirstOrDefaultAsync(item => item.Id == caseId, cancellationToken);

        return file is null
            ? (null, AppError.Create(ErrorCodes.NotFound, $"Case {caseId} does not exist."))
            : (file, null);
    }
}
