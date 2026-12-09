using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;

namespace OptimaFY.CaseSlaEngine.Domain;

/// <summary>
/// One SLA clock. Working time is accumulated in <see cref="ConsumedMinutes"/> while the clock is
/// paused, so the count never includes nights, weekends or holidays. Elapsed time is always derived
/// from the calendar, never from wall-clock deltas.
/// <para>
/// The clock is a <b>stopwatch</b>, not a deadline: pausing folds the elapsed run into the consumed total
/// and resuming starts a new segment, so a case that waits three days for the applicant still has exactly
/// the time it had left when it stopped (R4). The rule that drives it - unit, target, bands, working week
/// and the stages it pauses on - is snapshotted here at start, so a later edit to the customer's agreement
/// never rewrites a clock that is already running.
/// </para>
/// </summary>
public sealed class SlaTimer
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; private set; }

    /// <summary>The client code the agreement was resolved for; empty for a case with no client.</summary>
    public string CustomerId { get; private set; } = string.Empty;

    public string ReferenceNumber { get; private set; } = string.Empty;

    public SlaKind Kind { get; private set; }

    public SlaClockState State { get; private set; } = SlaClockState.Running;

    public SlaBand Band { get; private set; } = SlaBand.Green;

    /// <summary>Dimension and calendar of this clock: working or calendar, hours or days.</summary>
    public TatUnit Unit { get; private set; } = TatUnit.WorkingHours;

    /// <summary>The promised turn-around time, in <see cref="Unit"/>.</summary>
    public double Target { get; private set; } = 12;

    /// <summary>The customer's working week, as CSV. Ignored by the calendar units.</summary>
    public string WeekCsv { get; private set; } = WorkingWeek.MondayToFriday.ToCsv();

    /// <summary>Stages during which this clock is stopped, as CSV.</summary>
    public string PauseStagesCsv { get; private set; } = string.Empty;

    public double GreenMax { get; private set; } = SlaThresholds.Validation.GreenMax;

    public double AmberMax { get; private set; } = SlaThresholds.Validation.AmberMax;

    public double RedMax { get; private set; } = SlaThresholds.Validation.RedMax;

    public double PurpleMax { get; private set; } = SlaThresholds.Validation.PurpleMax;

    public DateTimeOffset StartedAt { get; private set; }

    public double ConsumedMinutes { get; private set; }

    public DateTimeOffset? RunningSince { get; private set; }

    public DateTimeOffset? PausedAt { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public DateTimeOffset LastEvaluatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public bool IsActive => State is SlaClockState.Running or SlaClockState.Paused;

    /// <summary>The bands this clock is scored against (its own snapshot, never the static defaults).</summary>
    public SlaThresholds Thresholds => new(GreenMax, AmberMax, RedMax, PurpleMax);

    public WorkingWeek Week => WorkingWeek.Parse(WeekCsv);

    public IReadOnlyList<CaseStage> PauseStages => TatClockRule.ParseStages(PauseStagesCsv);

    /// <summary>The rule this clock is running, restored from its snapshot.</summary>
    public TatClockRule Rule => new()
    {
        Kind = Kind,
        Unit = Unit,
        Target = Target,
        Week = Week,
        Thresholds = LegacyThresholds ?? Thresholds,
        PauseStages = PauseStages,
    };

    /// <summary>A row written before the snapshot existed has zeroed bands; fall back to the kind's defaults.</summary>
    internal SlaThresholds? LegacyThresholds => PurpleMax <= 0 ? SlaThresholds.For(Kind) : null;

    public static SlaTimer Start(
        Guid caseId,
        string referenceNumber,
        SlaKind kind,
        DateTimeOffset now,
        TatAgreement? agreement = null,
        string? customerId = null)
    {
        var start = now;
        var rule = (agreement ?? TatAgreement.Default()).Clock(kind);

        return new SlaTimer
        {
            CaseId = caseId,
            CustomerId = (customerId ?? string.Empty).Trim().ToUpperInvariant(),
            ReferenceNumber = referenceNumber,
            Kind = kind,
            State = SlaClockState.Running,
            Band = SlaBand.Green,
            Unit = rule.Unit,
            Target = rule.Target,
            WeekCsv = rule.Week.ToCsv(),
            PauseStagesCsv = rule.PauseStagesCsv,
            GreenMax = rule.Thresholds.GreenMax,
            AmberMax = rule.Thresholds.AmberMax,
            RedMax = rule.Thresholds.RedMax,
            PurpleMax = rule.Thresholds.PurpleMax,
            StartedAt = start,
            RunningSince = start,
            LastEvaluatedAt = start,
        };
    }

    /// <summary>
    /// The calendar this clock is actually measured on: the customer's own working week for a working-time
    /// unit, a 24/7 calendar for a calendar unit. Everything below goes through it, so "three calendar days"
    /// and "three working days" are the same code path with a different calendar.
    /// </summary>
    public IWorkingDayCalendar EffectiveCalendar(IWorkingDayCalendar calendar) =>
        Unit.UsesWorkingCalendar()
            ? calendar.WithWeek(Week)
            : CalendarDayCalendar.InZoneOf(calendar);

    /// <summary>The size of one unit of this clock, in minutes.</summary>
    public double MinutesPerUnit(IWorkingDayCalendar effectiveCalendar) =>
        Unit.IsHours() ? 60d : effectiveCalendar.WorkingMinutesPerDay;

    /// <summary>Elapsed time in the clock's own unit (hours or days, working or calendar).</summary>
    public double Elapsed(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var effective = EffectiveCalendar(calendar);
        var clock = WorkingTimeClock.Restore(StartedAt, ConsumedMinutes, RunningSince);
        var perUnit = MinutesPerUnit(effective);

        return perUnit <= 0 ? 0 : clock.ElapsedMinutesAt(now, effective) / perUnit;
    }

    /// <summary>Time left before the target; never negative, never rounding up to zero early.</summary>
    public double Remaining(DateTimeOffset now, IWorkingDayCalendar calendar) =>
        Math.Max(0, Target - Elapsed(now, calendar));

    /// <summary>How much of the target is gone, 0-100+.</summary>
    public double PercentUsed(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var elapsed = Elapsed(now, calendar);

        return Target <= 0 ? 0 : Math.Round(Math.Min(1000, elapsed / Target * 100d), 2);
    }

    /// <summary>
    /// The instant the target is projected to be reached if the clock keeps running. Working units walk the
    /// working calendar, so the projection skips nights, weekends and holidays.
    /// </summary>
    public DateTimeOffset? ProjectedDueAt(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var remaining = Remaining(now, calendar);

        if (remaining <= 0)
        {
            return now;
        }

        var effective = EffectiveCalendar(calendar);

        return Unit.IsHours()
            ? effective.AddWorkingHours(now, remaining)
            : effective.AddWorkingDays(now, (int)Math.Ceiling(remaining));
    }

    public bool Pause(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        if (State != SlaClockState.Running)
        {
            return false;
        }

        var effective = EffectiveCalendar(calendar);
        var clock = WorkingTimeClock.Restore(StartedAt, ConsumedMinutes, RunningSince);
        clock.Pause(now, effective);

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

    /// <summary>
    /// Restarts a clock that was closed, keeping everything it had already consumed: the case resumes with
    /// the remainder, never with a fresh budget. This is the difference between "the applicant answered" and
    /// "the applicant answered and the case has to earn its time back".
    /// </summary>
    public bool Reopen(DateTimeOffset now)
    {
        if (State != SlaClockState.Closed)
        {
            return false;
        }

        State = SlaClockState.Running;
        RunningSince = now;
        PausedAt = null;
        ClosedAt = null;
        ExpiredAt = null;
        LastEvaluatedAt = now;

        return true;
    }

    /// <summary>Whether the rule of this clock stops it while the case sits in <paramref name="stage"/>.</summary>
    public bool PausesOn(CaseStage stage) => PauseStages.Contains(stage);

    /// <summary>Recalculates the traffic-light band and detects a breach of the purple threshold.</summary>
    public SlaBandEvaluation Evaluate(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var elapsed = Elapsed(now, calendar);
        var thresholds = LegacyThresholds ?? Thresholds;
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
