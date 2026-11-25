using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;

namespace OptimaFY.CaseSlaEngine.Domain;

/// <summary>
/// One SLA clock. Working time is accumulated in <see cref="ConsumedMinutes"/> while the clock is
/// paused, so the count never includes nights, weekends or holidays. Elapsed time is always derived
/// from the calendar, never from wall-clock deltas.
/// </summary>
public sealed class SlaTimer
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; private set; }

    public string ReferenceNumber { get; private set; } = string.Empty;

    public SlaKind Kind { get; private set; }

    public SlaClockState State { get; private set; } = SlaClockState.Running;

    public SlaBand Band { get; private set; } = SlaBand.Green;

    public DateTimeOffset StartedAt { get; private set; }

    public double ConsumedMinutes { get; private set; }

    public DateTimeOffset? RunningSince { get; private set; }

    public DateTimeOffset? PausedAt { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public DateTimeOffset LastEvaluatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public bool IsActive => State is SlaClockState.Running or SlaClockState.Paused;

    public static SlaTimer Start(
        Guid caseId,
        string referenceNumber,
        SlaKind kind,
        DateTimeOffset now)
    {
        var start = now;

        return new SlaTimer
        {
            CaseId = caseId,
            ReferenceNumber = referenceNumber,
            Kind = kind,
            State = SlaClockState.Running,
            Band = SlaBand.Green,
            StartedAt = start,
            RunningSince = start,
            LastEvaluatedAt = start,
        };
    }

    /// <summary>Elapsed time in the clock's own unit: working hours for validation, days for insufficiencies.</summary>
    public double Elapsed(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var clock = WorkingTimeClock.Restore(StartedAt, ConsumedMinutes, RunningSince);

        return Kind == SlaKind.Validation
            ? clock.ElapsedHoursAt(now, calendar)
            : clock.ElapsedDaysAt(now, calendar);
    }

    public bool Pause(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        if (State != SlaClockState.Running)
        {
            return false;
        }

        var clock = WorkingTimeClock.Restore(StartedAt, ConsumedMinutes, RunningSince);
        clock.Pause(now, calendar);

        ConsumedMinutes = clock.ConsumedMinutes;
        RunningSince = clock.RunningSince;
        State = SlaClockState.Paused;
        PausedAt = now;
        LastEvaluatedAt = now;

        return true;
    }

    public bool Resume(DateTimeOffset now)
    {
        if (State != SlaClockState.Paused)
        {
            return false;
        }

        var clock = WorkingTimeClock.Restore(StartedAt, ConsumedMinutes, RunningSince);
        clock.Resume(now);

        ConsumedMinutes = clock.ConsumedMinutes;
        RunningSince = clock.RunningSince;
        State = SlaClockState.Running;
        PausedAt = null;
        LastEvaluatedAt = now;

        return true;
    }

    public bool Close(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        if (!IsActive)
        {
            return false;
        }

        Pause(now, calendar);

        State = SlaClockState.Closed;
        ClosedAt = now;
        LastEvaluatedAt = now;

        return true;
    }

    /// <summary>Recalculates the traffic-light band and detects a breach of the purple threshold.</summary>
    public SlaBandEvaluation Evaluate(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var elapsed = Elapsed(now, calendar);
        var thresholds = SlaThresholds.For(Kind);
        var band = thresholds.Classify(elapsed);
        var breached = elapsed > thresholds.PurpleMax;
        var previous = Band;

        Band = band;
        LastEvaluatedAt = now;

        if (breached && State == SlaClockState.Running)
        {
            State = SlaClockState.Expired;
            ExpiredAt = now;
        }

        return new SlaBandEvaluation(elapsed, previous, band, breached, State);
    }
}

public sealed record SlaBandEvaluation(
    double Elapsed, SlaBand Previous, SlaBand Current, bool Breached, SlaClockState State);
