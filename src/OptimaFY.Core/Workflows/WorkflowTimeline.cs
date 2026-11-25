namespace OptimaFY.Core.Workflows;

/// <summary>
/// Turns the working-day offsets of the BRD plans into durable <see cref="TimeSpan"/> delays.
/// A five-day working week plus two weekend days is the conservative padding: the timer may fire
/// late, never early, and the attempt is then validated against the calendar again.
/// </summary>
public static class WorkflowTimeline
{
    /// <summary>Working days to calendar days, padding weekends (5=7, 10=14, 21=29).</summary>
    public static int CalendarDaysFor(int workingDays) =>
        workingDays <= 0 ? 0 : workingDays + (workingDays / 5) * 2;

    public static TimeSpan DelayForWorkingDays(int workingDays) =>
        TimeSpan.FromDays(CalendarDaysFor(workingDays));

    /// <summary>Delay between attempt <paramref name="attemptNumber"/> and the next one in the plan.</summary>
    public static TimeSpan DelayAfterAttempt(int attemptNumber)
    {
        if (attemptNumber < 1 || attemptNumber >= Domain.Insufficiency.InsufficiencyPlan.MaxAttempts)
        {
            return TimeSpan.Zero;
        }

        var next = Domain.Insufficiency.InsufficiencyPlan.For(attemptNumber + 1);

        return DelayForWorkingDays(next.OffsetWorkingDays);
    }
}
