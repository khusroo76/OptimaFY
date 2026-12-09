namespace OptimaFY.Core.Time;

public static class WorkingDayCalendarExtensions
{
    /// <summary>
    /// The same calendar (time zone, day window, holidays) measured against another working week. A
    /// customer-specific TAT names its own week, and this is how the clocks apply it without a second
    /// configuration source or a mutable singleton.
    /// </summary>
    public static IWorkingDayCalendar WithWeek(this IWorkingDayCalendar calendar, Domain.Sla.WorkingWeek week)
    {
        var options = new WorkingDayOptions
        {
            TimeZoneId = calendar.Options.TimeZoneId,
            WorkingDays = week.Days.Select(day => day.ToString()).ToArray(),
            StartTime = calendar.Options.StartTime,
            EndTime = calendar.Options.EndTime,
            Holidays = calendar.Options.Holidays,
            InsufficiencyWindowWorkingDays = calendar.Options.InsufficiencyWindowWorkingDays,
            ValidationTargetWorkingHours = calendar.Options.ValidationTargetWorkingHours,
            FirstAttemptWorkingHours = calendar.Options.FirstAttemptWorkingHours,
        };

        return new WorkingDayCalendar(options);
    }
}
