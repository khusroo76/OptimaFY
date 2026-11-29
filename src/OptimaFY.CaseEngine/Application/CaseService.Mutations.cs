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

        var outcome = trigger switch
        {
            CaseTransitionTrigger.Activate => file.Activate(now),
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

    /// <summary>Consumes a terminal spoke result and re-runs the aggregation rule.</summary>
    public async Task<Result<CaseResponse>> RecordSpokeResultAsync(
        Guid caseId,
        SpokeType spoke,
        CheckResult result,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var recorded = file.RecordSpokeResult(spoke, result, _clock.UtcNow);

        if (recorded.IsFailure)
        {
            return Result<CaseResponse>.Fail(recorded.Error!);
        }

        await CommitAsync(file, EventContext.System, cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<Result<CaseResponse>> RecordSpokeMlrGapAsync(
        Guid caseId,
        SpokeType spoke,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var recorded = file.RecordSpokeMlrGap(spoke, reason, _clock.UtcNow);

        if (recorded.IsFailure)
        {
            return Result<CaseResponse>.Fail(recorded.Error!);
        }

        await CommitAsync(file, EventContext.System, cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<Result<CaseResponse>> RecordSpokeProgressAsync(
        Guid caseId,
        SpokeType spoke,
        SpokeStatusId status,
        CancellationToken cancellationToken = default)
    {
        var (file, error) = await LoadAsync(caseId, cancellationToken);

        if (file is null)
        {
            return Result<CaseResponse>.Fail(error!);
        }

        var recorded = file.RecordSpokeProgress(spoke, status, _clock.UtcNow);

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
            .Include(item => item.SpokeChecks)
            .FirstOrDefaultAsync(item => item.Id == caseId, cancellationToken);

        return file is null
            ? (null, AppError.Create(ErrorCodes.NotFound, $"Case {caseId} does not exist."))
            : (file, null);
    }
}
