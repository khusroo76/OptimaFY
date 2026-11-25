using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Persistence;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>
/// Owns the insufficiency lifecycle: 21 working day window, seven-attempt plan, status machine.
/// CaseEngine mirrors the status it publishes, never the other way around.
/// </summary>
public sealed class InsufficiencyService
{
    private readonly InsuffDbContext _db;
    private readonly ISystemClock _clock;
    private readonly IWorkingDayCalendar _calendar;

    public InsufficiencyService(InsuffDbContext db, ISystemClock clock, IWorkingDayCalendar calendar)
    {
        _db = db;
        _clock = clock;
        _calendar = calendar;
    }

    /// <summary>Idempotent: called once per case.insufficiency-marked event.</summary>
    public async Task<Result<InsufficiencyResponse>> RaiseAsync(
        Guid caseId,
        string referenceNumber,
        InsufficiencyType type,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var open = await _db.Insufficiencies
            .Include(insufficiency => insufficiency.Attempts)
            .FirstOrDefaultAsync(insufficiency => insufficiency.CaseId == caseId && insufficiency.ResolvedAt == null,
                cancellationToken);

        if (open is not null)
        {
            return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(open));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result<InsufficiencyResponse>.Fail(
                ErrorCodes.ReasonRequired, "An insufficiency needs a reason.");
        }

        var now = _clock.UtcNow;
        var insufficiency = Insufficiency.Raise(caseId, referenceNumber, type, reason, now, _calendar);

        var raised = insufficiency.RaiseToApplicant(now);

        if (raised.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(raised.Error!);
        }

        _db.Insufficiencies.Add(insufficiency);

        EnqueueRaised(insufficiency, now);
        EnqueueStatus(insufficiency, now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    public async Task<Result<InsufficiencyResponse>> RecordAttemptAsync(
        Guid insufficiencyId,
        int attemptNumber,
        AttemptOutcome outcome,
        string performedBy,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var recorded = insufficiency.RecordAttempt(attemptNumber, outcome, performedBy, notes, now);

        if (recorded.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(recorded.Error!);
        }

        var attempt = recorded.Value;

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyAttemptRecorded,
            new InsufficiencyAttemptPayload(
                insufficiency.CaseId,
                insufficiency.Id,
                attempt.AttemptNumber,
                attempt.Channel,
                outcome,
                performedBy,
                now,
                InsufficiencyPlan.MaxAttempts - attempt.AttemptNumber),
            now, EventContext.System, insufficiency.CaseId);

        // A promised or answered contact moves the window into "response received".
        if (outcome is AttemptOutcome.Answered or AttemptOutcome.PromisedToSubmit
            && insufficiency.Status is InsufficiencyStatusId.RaisedToApplicant or InsufficiencyStatusId.FollowUp1Issued)
        {
            insufficiency.RecordResponse(now);
            EnqueueStatus(insufficiency, now);
        }
        else if (attempt.AttemptNumber >= InsufficiencyPlan.MaxAttempts)
        {
            insufficiency.MarkFulfilmentUnsuccessful(now);
            EnqueueStatus(insufficiency, now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    public async Task<Result<InsufficiencyResponse>> IssueFollowUpAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var result = insufficiency.IssueFollowUp(now);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    /// <summary>Moves an open insufficiency to "response received" (applicant submitted corrections).</summary>
    public async Task RecordResponseIfOpenAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, _) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null || !insufficiency.IsOpen)
        {
            return;
        }

        var now = _clock.UtcNow;

        if (insufficiency.RecordResponse(now).IsFailure)
        {
            return;
        }

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result<InsufficiencyResponse>> ResolveAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;

        if (insufficiency.Status != InsufficiencyStatusId.ResponseReceived)
        {
            var response = insufficiency.RecordResponse(now);

            if (response.IsFailure)
            {
                return Result<InsufficiencyResponse>.Fail(response.Error!);
            }
        }

        var resolved = insufficiency.Resolve(now);

        if (resolved.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(resolved.Error!);
        }

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyResolved,
            Payload(insufficiency), now, EventContext.System, insufficiency.CaseId);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    /// <summary>Applicant rejected the shortcomings as out of scope; the case returns to the agent.</summary>
    public async Task<Result<InsufficiencyResponse>> ReturnAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var result = insufficiency.Return(now);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyReturned,
            Payload(insufficiency), now, EventContext.System, insufficiency.CaseId);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    /// <summary>Called by the sweep when the 21 working day window elapsed (or attempts ran out).</summary>
    public async Task<Result<InsufficiencyResponse>> ExpireAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;

        if (!insufficiency.IsWindowExpired(now) && insufficiency.AttemptCount < InsufficiencyPlan.MaxAttempts)
        {
            return Result<InsufficiencyResponse>.Fail(ErrorCodes.StatusNotAllowed,
                "The response window is still open.");
        }

        var result = insufficiency.MarkFulfilmentUnsuccessful(now);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyUnsuccessful,
            Payload(insufficiency), now, EventContext.System, insufficiency.CaseId);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    public async Task<Result<InsufficiencyResponse>> GetAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        return insufficiency is null
            ? Result<InsufficiencyResponse>.Fail(error!)
            : Result<InsufficiencyResponse>.Ok(InsufficiencyResponse.From(insufficiency));
    }

    public async Task<IReadOnlyList<InsufficiencyResponse>> ListForCaseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var insufficiencies = await _db.Insufficiencies
            .AsNoTracking()
            .Include(item => item.Attempts)
            .Where(item => item.CaseId == caseId)
            .OrderBy(item => item.RaisedAt)
            .ToArrayAsync(cancellationToken);

        return insufficiencies.Select(InsufficiencyResponse.From).ToArray();
    }

    private async Task<(Insufficiency? Insufficiency, AppError? Error)> LoadAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken)
    {
        var insuff = await _db.Insufficiencies
            .Include(item => item.Attempts)
            .FirstOrDefaultAsync(item => item.Id == insufficiencyId, cancellationToken);

        return insuff is null
            ? (null, AppError.Create(ErrorCodes.InsufficiencyNotFound,
                $"Insufficiency {insufficiencyId} does not exist."))
            : (insuff, null);
    }

    private void EnqueueRaised(Insufficiency insufficiency, DateTimeOffset now) =>
        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyRaised,
            Payload(insufficiency), now, EventContext.System, insufficiency.CaseId);

    private void EnqueueStatus(Insufficiency insufficiency, DateTimeOffset now) =>
        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyStatusChanged,
            Payload(insufficiency), now, EventContext.System, insufficiency.CaseId);

    private static InsufficiencyEventPayload Payload(Insufficiency insufficiency) => new(
        insufficiency.CaseId,
        insufficiency.Id,
        insufficiency.Type,
        insufficiency.Status,
        insufficiency.SlaBand,
        insufficiency.AttemptCount,
        insufficiency.NextAttemptDueAt,
        insufficiency.WindowEndsAt,
        insufficiency.Reason);
}
