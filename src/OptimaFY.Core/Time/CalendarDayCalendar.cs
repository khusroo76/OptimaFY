using System.Globalization;

namespace OptimaFY.Core.Time;

/// <summary>
/// A 24/7 calendar: every day is a working day, the day window is midnight to midnight and there are no
/// holidays. It is what a <see cref="Domain.Sla.TatUnit.CalendarHours"/> or
/// <see cref="Domain.Sla.TatUnit.CalendarDays"/> clock is measured on, so a contract written in calendar
/// days behaves like wall-clock time while still going through the same
/// <see cref="IWorkingDayCalendar"/> arithmetic as a working-time clock - one code path, two calendars.
/// </summary>
public sealed class CalendarDayCalendar : IWorkingDayCalendar
{
    public CalendarDayCalendar(WorkingDayOptions? options = null, TimeZoneInfo? timeZone = null)
    {
        Options = options ?? new WorkingDayOptions();
        TimeZone = timeZone ?? ResolveTimeZone(Options.TimeZoneId);
    }

    public WorkingDayOptions Options { get; }

    public TimeZoneInfo TimeZone { get; }

    /// <summary>A calendar day is 24 hours, which is what makes "days" and "hours" interconvertible.</summary>
    public double WorkingMinutesPerDay => 24 * 60;

    public DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZone).DateTime);

    public bool IsWorkingDay(DateOnly date) => true;

    /// <summary>Calendar time never waits for a window: the instant itself is the current moment.</summary>
    public DateTimeOffset NextWorkingMoment(DateTimeOffset at) => at;

    public DateTimeOffset AddWorkingMinutes(DateTimeOffset start, double minutes) =>
        minutes <= 0 ? start : start.AddMinutes(minutes);

    public DateTimeOffset AddWorkingHours(DateTimeOffset start, double hours) =>
        AddWorkingMinutes(start, hours * 60);

    public DateTimeOffset AddWorkingDays(DateTimeOffset start, int days) =>
        days <= 0 ? start : start.AddDays(days);

    public double WorkingMinutesBetween(DateTimeOffset from, DateTimeOffset to) =>
        to <= from ? 0 : (to - from).TotalMinutes;

    public double WorkingHoursBetween(DateTimeOffset from, DateTimeOffset to) =>
        WorkingMinutesBetween(from, to) / 60d;

    public double WorkingDaysBetween(DateTimeOffset from, DateTimeOffset to) =>
        WorkingMinutesBetween(from, to) / WorkingMinutesPerDay;

    private static TimeZoneInfo ResolveTimeZone(string? id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(
                string.IsNullOrWhiteSpace(id) ? "Asia/Riyadh" : id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>The 24/7 calendar in the same zone as the calendar it replaces.</summary>
    public static CalendarDayCalendar InZoneOf(IWorkingDayCalendar calendar) =>
        new(calendar.Options, calendar.TimeZone);

    public static CalendarDayCalendar From(string timeZoneId) =>
        new(new WorkingDayOptions { TimeZoneId = timeZoneId });

    public static CalendarDayCalendar Utc { get; } = new(new WorkingDayOptions { TimeZoneId = "UTC" }, TimeZoneInfo.Utc);

    /// <summary>Formats an instant for the log lines the sweepers emit.</summary>
    public string Describe(DateTimeOffset at) =>
        at.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
