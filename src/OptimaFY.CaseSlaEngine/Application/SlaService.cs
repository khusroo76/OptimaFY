using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseSlaEngine.Domain;
using OptimaFY.CaseSlaEngine.Persistence;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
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
    DateTimeOffset At);

public sealed record SlaTimerResponse(
    Guid Id,
    Guid CaseId,
    string ReferenceNumber,
    SlaKind Kind,
    SlaBand Band,
    SlaClockState State,
    double Elapsed,
    DateTimeOffset StartedAt,
    DateTimeOffset? PausedAt,
    DateTimeOffset? ExpiredAt,
    DateTimeOffset? ClosedAt)
{
    public static SlaTimerResponse From(SlaTimer timer, double elapsed) => new(
        timer.Id, timer.CaseId, timer.ReferenceNumber, timer.Kind, timer.Band, timer.State,
        Math.Round(elapsed, 2), timer.StartedAt, timer.PausedAt, timer.ExpiredAt, timer.ClosedAt);
}

/// <summary>
/// Runs both SLA clocks. Bands come from <see cref="SlaThresholds"/>; elapsed time from the working
/// calendar, so a case that waits over a weekend does not turn amber.
/// </summary>
public sealed class SlaService
{
    private readonly SlaDbContext _db;
    private readonly ISystemClock _clock;
    private readonly IWorkingDayCalendar _calendar;

    public SlaService(SlaDbContext db, ISystemClock clock, IWorkingDayCalendar calendar)
    {
        _db = db;
        _clock = clock;
        _calendar = calendar;
    }

    public async Task<Result<SlaTimerResponse>> StartAsync(
        Guid caseId,
        string referenceNumber,
        SlaKind kind,
        CancellationToken cancellationToken = default)
    {
        var existing = await FindAsync(caseId, kind, cancellationToken);

        if (existing is not null)
        {
            return Result<SlaTimerResponse>.Ok(
                SlaTimerResponse.From(existing, existing.Elapsed(_clock.UtcNow, _calendar)));
        }

        var timer = SlaTimer.Start(caseId, referenceNumber, kind, _clock.UtcNow);

        _db.Timers.Add(timer);
        Enqueue(timer, EventTypes.SlaStarted, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, 0));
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

    public async Task<Result<SlaTimerResponse>> CloseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var timers = await _db.Timers
            .Where(timer => timer.CaseId == caseId && timer.State != SlaClockState.Closed)
            .ToArrayAsync(cancellationToken);

        var now = _clock.UtcNow;

        foreach (var timer in timers)
        {
            if (timer.Close(now, _calendar))
            {
                Enqueue(timer, EventTypes.SlaClosed, cancellationToken, now);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(timers.Length == 0
            ? SlaTimerResponse.From(SlaTimer.Start(caseId, string.Empty, SlaKind.Validation, now), 0)
            : SlaTimerResponse.From(timers[0], timers[0].Elapsed(now, _calendar)));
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
        var evaluation = timer.Evaluate(now, _calendar);

        if (evaluation.Current != evaluation.Previous)
        {
            Enqueue(timer, EventTypes.SlaBandChanged, cancellationToken, now);
        }

        if (evaluation.Breached && timer.ExpiredAt == now)
        {
            Enqueue(timer, EventTypes.SlaBreached, cancellationToken, now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, evaluation.Elapsed));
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
            .Select(timer => SlaTimerResponse.From(timer, timer.Elapsed(now, _calendar)))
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
            var evaluation = timer.Evaluate(now, _calendar);

            if (evaluation.Current != evaluation.Previous)
            {
                Enqueue(timer, EventTypes.SlaBandChanged, cancellationToken, now);
                changes++;
            }

            if (evaluation.Breached && timer.ExpiredAt == now)
            {
                Enqueue(timer, EventTypes.SlaBreached, cancellationToken, now);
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

        Enqueue(timer, eventType, cancellationToken, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<SlaTimerResponse>.Ok(SlaTimerResponse.From(timer, timer.Elapsed(now, _calendar)));
    }

    private Task<SlaTimer?> FindAsync(Guid caseId, SlaKind kind, CancellationToken cancellationToken) =>
        _db.Timers.FirstOrDefaultAsync(timer => timer.CaseId == caseId && timer.Kind == kind, cancellationToken);

    private void Enqueue(
        SlaTimer timer,
        string eventType,
        CancellationToken cancellationToken,
        DateTimeOffset? at = null)
    {
        var now = at ?? _clock.UtcNow;

        _db.Enqueue(Topics.SlaEvents, eventType,
            new SlaEventPayload(timer.CaseId, timer.Kind, timer.Band, timer.State,
                timer.Elapsed(now, _calendar), now),
            now, EventContext.System, timer.CaseId);
    }
}
