namespace OptimaFY.Core.Time;

/// <summary>
/// Accumulates consumed working time (in minutes) and supports pause/resume without drift.
/// Pausing folds the elapsed run into <see cref="ConsumedMinutes"/>; resuming just records a new
/// start. Reading is always <c>ConsumedMinutes + running segment</c>, so a rejected correction
/// resumes with the remaining time and never resets the clock (BRD §6.2).
/// </summary>
public sealed class WorkingTimeClock
{
    private WorkingTimeClock(DateTimeOffset createdAt, double consumedMinutes, DateTimeOffset? runningSince)
    {
        CreatedAt = createdAt;
        ConsumedMinutes = consumedMinutes;
        RunningSince = runningSince;
    }

    public DateTimeOffset CreatedAt { get; }

    public double ConsumedMinutes { get; private set; }

    public DateTimeOffset? RunningSince { get; private set; }

    public bool IsRunning => RunningSince.HasValue;

    public static WorkingTimeClock Start(DateTimeOffset at) => new(at, 0, at);

    public static WorkingTimeClock Stopped(DateTimeOffset at) => new(at, 0, null);

    public static WorkingTimeClock Restore(DateTimeOffset createdAt, double consumedMinutes, DateTimeOffset? runningSince) =>
        new(createdAt, Math.Max(0, consumedMinutes), runningSince);

    /// <summary>Total working minutes consumed at <paramref name="now"/> (never decreases).</summary>
    public double ElapsedMinutesAt(DateTimeOffset now, IWorkingDayCalendar calendar) =>
        ConsumedMinutes + (RunningSince is { } since ? calendar.WorkingMinutesBetween(since, now) : 0);

    public double ElapsedHoursAt(DateTimeOffset now, IWorkingDayCalendar calendar) =>
        ElapsedMinutesAt(now, calendar) / 60d;

    public double ElapsedDaysAt(DateTimeOffset now, IWorkingDayCalendar calendar) =>
        ElapsedMinutesAt(now, calendar) / calendar.WorkingMinutesPerDay;

    public void Pause(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        if (RunningSince is null)
        {
            return;
        }

        ConsumedMinutes = ElapsedMinutesAt(now, calendar);
        RunningSince = null;
    }

    public void Resume(DateTimeOffset now)
    {
        if (RunningSince is not null)
        {
            return;
        }

        RunningSince = now;
    }

    public void Stop(DateTimeOffset now, IWorkingDayCalendar calendar) => Pause(now, calendar);
}
