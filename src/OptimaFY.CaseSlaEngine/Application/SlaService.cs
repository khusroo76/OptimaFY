using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseSlaEngine.Domain;
using OptimaFY.CaseSlaEngine.Persistence;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;

namespace OptimaFY.CaseSlaEngine.Application;

/// <summary>Published on fy.sla.events.</summary>
public sealed record SlaEventPayload(
    Guid CaseId,
    SlaKind Kind,
    SlaBand Band,
    SlaClockState State,
    double Elapsed,
    DateTimeOffset At,
    string? CustomerId = null,
    double? Remaining = null,
    double? Target = null,
    string? Unit = null);

/// <summary>
/// One clock as the case screen reads it: the colour, the state, how much of the target is gone, where the
/// pause rule currently holds it and when it is projected to expire.
/// </summary>
public sealed record SlaTimerResponse(
    Guid Id,
    Guid CaseId,
    string? CustomerId,
    string ReferenceNumber,
    SlaKind Kind,
    SlaBand Band,
    SlaClockState State,
    double Elapsed,
    DateTimeOffset StartedAt,
    DateTimeOffset? PausedAt,
    DateTimeOffset? ExpiredAt,
    DateTimeOffset? ClosedAt,
    TatUnit Unit = TatUnit.WorkingHours,
    double Target = 0,
    double Remaining = 0,
    double PercentUsed = 0,
    SlaThresholds? Thresholds = null,
    IReadOnlyList<string>? PauseStages = null,
    DateTimeOffset? ProjectedDueAt = null)
{
    public static SlaTimerResponse From(SlaTimer timer, DateTimeOffset now, IWorkingDayCalendar calendar) => new(
        timer.Id,
        timer.CaseId,
        string.IsNullOrWhiteSpace(timer.CustomerId) ? null : timer.CustomerId,
        timer.ReferenceNumber,
        timer.Kind,
        timer.Band,
        timer.State,
        Math.Round(timer.Elapsed(now, calendar), 4),
        timer.StartedAt,
        timer.PausedAt,
        timer.ExpiredAt,
        timer.ClosedAt,
        timer.Unit,
        timer.Target,
        Math.Round(timer.Remaining(now, calendar), 4),
        timer.PercentUsed(now, calendar),
        timer.Thresholds,
        timer.PauseStages.Select(stage => stage.ToString()).ToArray(),
        timer.State == SlaClockState.Running ? timer.ProjectedDueAt(now, calendar) : null);
}

/// <summary>
/// Runs both SLA clocks for a case. Every clock carries its own snapshot of the rule that drives it
/// (<see cref="SlaTimer.Unit"/>, <see cref="SlaTimer.Target"/>, bands, working week and pause stages), so two
/// cases of two clients can be measured differently in the same database and a later edit to a customer's
/// agreement never rewrites a clock that is already running.
/// <para>
/// Pausing is <b>stage driven</b>: the case lifecycle tells this service which stage the case reached and each
/// clock decides, from its own rule, whether that stage stops it. There is no per-stage code path, so a
/// customer can negotiate "pause the case clock while the applicant owes us documents" (the default), "pause
/// the insufficiency clock while we review the corrections" (also the default) or any other pair of stages.
/// Leaving a paused stage resumes the clock from the remainder it had consumed, never from zero.
/// </para>
/// </summary>
public sealed class SlaService
{
    private readonly SlaDbContext _db;
    private readonly ISystemClock _clock;
    private readonly IWorkingDayCalendar _calendar;
    private readonly ITatAgreementSource _agreements;

    public SlaService(
        SlaDbContext db,
        ISystemClock clock,
        IWorkingDayCalendar calendar,
        ITatAgreementSource agreements)
    {
        _db = db;
        _clock = clock;
        _calendar = calendar;
        _agreements = agreements;
    }

    /// <summary>
    /// Starts one clock, pinning the customer's agreement onto it. A clock that already exists and is
    /// running is returned untouched; one that was closed (the case became sufficient and then reopened) is
    /// <b>reopened with its remainder</b> instead of being left dead - which is why a second insufficiency
    /// round no longer finds a closed row and stops measuring.
    /// </summary>
    public async Task<Result<SlaTimerResponse>> StartAsync(
        Guid caseId,
        string referenceNumber,
        SlaKind kind,
        string? customerId = null,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var existing = await FindAsync(caseId, kind, cancellationToken);

        if (existing is not null)
        {
            if (existing.Reopen(now))
            {
                Enqueue(existing, EventTypes.SlaResumed, now);
                await _db.SaveChangesAsync(cancellationToken);
            }

            return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(existing, now, _calendar));
        }

        var agreement = await _agreements.ResolveAsync(customerId, cancellationToken);
        var timer = SlaTimer.Start(caseId, referenceNumber, kind, now, agreement, customerId ?? agreement.CustomerId);

        _db.Timers.Add(timer);
        Enqueue(timer, EventTypes.SlaStarted, now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, now, _calendar));
    }

    /// <summary>
    /// Applies the customer's pause rules to the stage the case just reached: every active clock whose rule
    /// names this stage is stopped, every active clock that was stopped by a previous stage is resumed. It is
    /// idempotent - the clock itself refuses a redundant transition - so a redelivered event is harmless.
    /// </summary>
    public async Task<IReadOnlyList<SlaTimerResponse>> ApplyStageAsync(
        Guid caseId,
        CaseStage stage,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var timers = await _db.Timers
            .Where(timer => timer.CaseId == caseId
                            && (timer.State == SlaClockState.Running || timer.State == SlaClockState.Paused))
            .OrderBy(timer => timer.Kind)
            .ToArrayAsync(cancellationToken);

        foreach (var timer in timers)
        {
            if (timer.PausesOn(stage))
            {
                if (timer.Pause(now, _calendar))
                {
                    Enqueue(timer, EventTypes.SlaPaused, now);
                }

                continue;
            }

            if (timer.Resume(now))
            {
                Enqueue(timer, EventTypes.SlaResumed, now);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        return timers.Select(timer => SlaTimerResponse.From(timer, now, _calendar)).ToArray();
    }

    public Task<Result<SlaTimerResponse>> PauseAsync(
        Guid caseId,
        SlaKind kind,
        CancellationToken cancellationToken = default) =>
        MutateAsync(caseId, kind, EventTypes.SlaPaused,
            (timer, now) => timer.Pause(now, _calendar), cancellationToken);

    public Task<Result<SlaTimerResponse>> ResumeAsync(
        Guid caseId,
        SlaKind kind,
        CancellationToken cancellationToken = default) =>
        MutateAsync(caseId, kind, EventTypes.SlaResumed,
            (timer, now) => timer.Resume(now), cancellationToken);

    /// <summary>
    /// Restarts a closed clock with the time it had left. Used when a case that was sufficient comes back
    /// (a rejected finalisation, a reopened file) so the desk continues on its remainder rather than a budget.
    /// </summary>
    public Task<Result<SlaTimerResponse>> ReopenAsync(
        Guid caseId,
        SlaKind kind,
        CancellationToken cancellationToken = default) =>
        MutateAsync(caseId, kind, EventTypes.SlaResumed,
            (timer, now) => timer.Reopen(now), cancellationToken);

    /// <summary>Closes every clock of the case: the workflow is over, so the measurement is.</summary>
    public async Task<Result<SlaTimerResponse>> CloseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var timers = await _db.Timers
            .Where(timer => timer.CaseId == caseId && timer.State != SlaClockState.Closed)
            .OrderBy(timer => timer.Kind)
            .ToArrayAsync(cancellationToken);

        foreach (var timer in timers)
        {
            if (timer.Close(now, _calendar))
            {
                Enqueue(timer, EventTypes.SlaClosed, now);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        if (timers.Length == 0)
        {
            var existing = await _db.Timers
                .AsNoTracking()
                .Where(timer => timer.CaseId == caseId)
                .OrderBy(timer => timer.Kind)
                .ToArrayAsync(cancellationToken);

            return existing.Length == 0
                ? Result<SlaTimerResponse>.Fail(ErrorCodes.NotFound, $"No SLA clock exists for case {caseId}.")
                : Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(existing[0], now, _calendar));
        }

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timers[0], now, _calendar));
    }

    /// <summary>
    /// Closes one clock and leaves the other alone. An accepted correction ends the applicant's window, but
    /// the case clock must keep running: the desk still owes the report.
    /// </summary>
    public async Task<Result<SlaTimerResponse>> CloseAsync(
        Guid caseId,
        SlaKind kind,
        CancellationToken cancellationToken = default)
    {
        var timer = await FindAsync(caseId, kind, cancellationToken);

        if (timer is null)
        {
            return Result<SlaTimerResponse>.Fail(ErrorCodes.NotFound,
                $"No '{kind}' SLA clock exists for case {caseId}.");
        }

        var now = _clock.UtcNow;

        if (timer.Close(now, _calendar))
        {
            Enqueue(timer, EventTypes.SlaClosed, now);
            await _db.SaveChangesAsync(cancellationToken);
        }

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, now, _calendar));
    }

    /// <summary>Recomputes the band; publishes a band change and a breach when they happen.</summary>
    public async Task<Result<SlaTimerResponse>> EvaluateAsync(
        Guid caseId,
        SlaKind kind,
        CancellationToken cancellationToken = default)
    {
        var timer = await FindAsync(caseId, kind, cancellationToken);

        if (timer is null)
        {
            return Result<SlaTimerResponse>.Fail(ErrorCodes.NotFound,
                $"No '{kind}' SLA clock exists for case {caseId}.");
        }

        var now = _clock.UtcNow;
        Evaluate(timer, now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, now, _calendar));
    }

    /// <summary>Recomputes every clock of the case, so a stage change refreshes both colours in one pass.</summary>
    public async Task<IReadOnlyList<SlaTimerResponse>> EvaluateAllAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var timers = await _db.Timers
            .Where(timer => timer.CaseId == caseId && timer.State != SlaClockState.Closed)
            .OrderBy(timer => timer.Kind)
            .ToArrayAsync(cancellationToken);

        foreach (var timer in timers)
        {
            Evaluate(timer, now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return timers.Select(timer => SlaTimerResponse.From(timer, now, _calendar)).ToArray();
    }

    public async Task<IReadOnlyList<SlaTimerResponse>> ListForCaseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var timers = await _db.Timers
            .AsNoTracking()
            .Where(timer => timer.CaseId == caseId)
            .OrderBy(timer => timer.Kind)
            .ToArrayAsync(cancellationToken);

        return timers
            .Select(timer => SlaTimerResponse.From(timer, now, _calendar))
            .ToArray();
    }

    /// <summary>Sweeper entry point: evaluates every active clock in one batch.</summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var timers = await _db.Timers
            .Where(timer => timer.State == SlaClockState.Running || timer.State == SlaClockState.Paused)
            .ToArrayAsync(cancellationToken);

        var changes = 0;

        foreach (var timer in timers)
        {
            if (Evaluate(timer, now))
            {
                changes++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        return changes;
    }

    private async Task<Result<SlaTimerResponse>> MutateAsync(
        Guid caseId,
        SlaKind kind,
        string eventType,
        Func<SlaTimer, DateTimeOffset, bool> mutate,
        CancellationToken cancellationToken)
    {
        var timer = await FindAsync(caseId, kind, cancellationToken);

        if (timer is null)
        {
            return Result<SlaTimerResponse>.Fail(ErrorCodes.NotFound,
                $"No '{kind}' SLA clock exists for case {caseId}.");
        }

        var now = _clock.UtcNow;

        if (!mutate(timer, now))
        {
            return Result<SlaTimerResponse>.Fail(ErrorCodes.Conflict,
                $"The '{kind}' SLA clock cannot change state from '{timer.State}'.");
        }

        Enqueue(timer, eventType, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, now, _calendar));
    }

    /// <summary>Evaluates one clock and publishes what changed. Returns true when anything was published.</summary>
    private bool Evaluate(SlaTimer timer, DateTimeOffset now)
    {
        var evaluation = timer.Evaluate(now, _calendar);
        var changed = false;

        if (evaluation.Current != evaluation.Previous)
        {
            Enqueue(timer, EventTypes.SlaBandChanged, now);
            changed = true;
        }

        if (evaluation.Breached && timer.ExpiredAt == now)
        {
            Enqueue(timer, EventTypes.SlaBreached, now);
            changed = true;
        }

        return changed;
    }

    private Task<SlaTimer?> FindAsync(Guid caseId, SlaKind kind, CancellationToken cancellationToken) =>
        _db.Timers.FirstOrDefaultAsync(timer => timer.CaseId == caseId && timer.Kind == kind, cancellationToken);

    private void Enqueue(SlaTimer timer, string eventType, DateTimeOffset now) =>
        _db.Enqueue(Topics.SlaEvents, eventType,
            new SlaEventPayload(
                timer.CaseId,
                timer.Kind,
                timer.Band,
                timer.State,
                Math.Round(timer.Elapsed(now, _calendar), 4),
                now,
                string.IsNullOrWhiteSpace(timer.CustomerId) ? null : timer.CustomerId,
                Math.Round(timer.Remaining(now, _calendar), 4),
                timer.Target,
                timer.Unit.ToString()),
            now, EventContext.System, timer.CaseId);
}
