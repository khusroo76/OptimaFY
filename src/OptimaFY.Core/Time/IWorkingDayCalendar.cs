namespace OptimaFY.Core.Time;

/// <summary>All working-time arithmetic used by the SLA clocks and the attempt scheduler.</summary>
public interface IWorkingDayCalendar
{
    WorkingDayOptions Options { get; }

    TimeZoneInfo TimeZone { get; }

    /// <summary>Length of a working day window in minutes (e.g. 480 for 08:00-16:00).</summary>
    double WorkingMinutesPerDay { get; }

    DateOnly LocalDate(DateTimeOffset at);

    bool IsWorkingDay(DateOnly date);

    /// <summary>Returns <paramref name="at"/> if it falls inside a working window, otherwise the next window start.</summary>
    DateTimeOffset NextWorkingMoment(DateTimeOffset at);

    DateTimeOffset AddWorkingMinutes(DateTimeOffset start, double minutes);

    DateTimeOffset AddWorkingHours(DateTimeOffset start, double hours);

    /// <summary>Adds working days keeping the time of day (clamped into the working window).</summary>
    DateTimeOffset AddWorkingDays(DateTimeOffset start, int days);

    double WorkingMinutesBetween(DateTimeOffset from, DateTimeOffset to);

    double WorkingHoursBetween(DateTimeOffset from, DateTimeOffset to);

    /// <summary>Working days between two instants (fractional, e.g. 9.5).</summary>
    double WorkingDaysBetween(DateTimeOffset from, DateTimeOffset to);
}
