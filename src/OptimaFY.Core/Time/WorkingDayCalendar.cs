using System.Globalization;

namespace OptimaFY.Core.Time;

/// <summary>
/// Working calendar implementation. Pure and deterministic: no clock, no I/O, fully unit tested.
/// All public methods accept/return <see cref="DateTimeOffset"/> and convert internally to the
/// configured time zone wall clock.
/// </summary>
public sealed class WorkingDayCalendar : IWorkingDayCalendar
{
    private readonly HashSet<DayOfWeek> _workingDays;
    private readonly HashSet<DateOnly> _holidays;
    private readonly TimeSpan _windowStart;
    private readonly TimeSpan _windowEnd;

    public WorkingDayCalendar(WorkingDayOptions options)
    {
        Options = options;
        TimeZone = ResolveTimeZone(options.TimeZoneId);
        _workingDays = options.WorkingDays
            .Select(day => Enum.Parse<DayOfWeek>(day, ignoreCase: true))
            .ToHashSet();
        _holidays = options.Holidays
            .Select(date => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture))
            .ToHashSet();
        _windowStart = TimeSpan.Parse(options.WorkStart, CultureInfo.InvariantCulture);
        _windowEnd = TimeSpan.Parse(options.WorkEnd, CultureInfo.InvariantCulture);

        if (_windowEnd <= _windowStart)
        {
            throw new InvalidOperationException("WorkingDay:WorkEnd must be after WorkingDay:WorkStart.");
        }
    }

    public WorkingDayOptions Options { get; }

    public TimeZoneInfo TimeZone { get; }

    public double WorkingMinutesPerDay => (_windowEnd - _windowStart).TotalMinutes;

    public DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(ToWallClock(at));

    public bool IsWorkingDay(DateOnly date) =>
        _workingDays.Contains(date.DayOfWeek) && !_holidays.Contains(date);

    public DateTimeOffset NextWorkingMoment(DateTimeOffset at)
    {
        var wall = ToWallClock(at);
        var day = DateOnly.FromDateTime(wall);

        if (IsWorkingDay(day))
        {
            var open = At(day, _windowStart);
            var close = At(day, _windowEnd);

            if (wall >= open && wall < close)
            {
                return at;
            }

            if (wall < open)
            {
                return FromWallClock(open);
            }
        }

        return FromWallClock(NextWindowStart(wall));
    }

    public DateTimeOffset AddWorkingMinutes(DateTimeOffset start, double minutes)
    {
        if (minutes <= 0)
        {
            return start;
        }

        var cursor = ToWallClock(start);
        var day = DateOnly.FromDateTime(cursor);

        if (!IsWorkingDay(day))
        {
            cursor = NextWindowStart(cursor);
        }
        else if (cursor.TimeOfDay < _windowStart)
        {
            cursor = At(day, _windowStart);
        }
        else if (cursor.TimeOfDay >= _windowEnd)
        {
            cursor = NextWindowStart(cursor);
        }

        var remaining = minutes;

        while (remaining > 0)
        {
            var close = At(DateOnly.FromDateTime(cursor), _windowEnd);
            var available = (close - cursor).TotalMinutes;

            if (available <= 0)
            {
                cursor = NextWindowStart(cursor);
                continue;
            }

            if (remaining <= available)
            {
                cursor = cursor.AddMinutes(remaining);
                remaining = 0;
            }
            else
            {
                remaining -= available;
                cursor = NextWindowStart(close);
            }
        }

        return FromWallClock(cursor);
    }

    public DateTimeOffset AddWorkingHours(DateTimeOffset start, double hours) =>
        AddWorkingMinutes(start, hours * 60);

    public DateTimeOffset AddWorkingDays(DateTimeOffset start, int days)
    {
        if (days <= 0)
        {
            return start;
        }

        var normalized = NextWorkingMoment(start);
        var wall = ToWallClock(normalized);
        var timeOfDay = TimeSpan.FromTicks(wall.TimeOfDay.Ticks);

        var day = DateOnly.FromDateTime(wall);
        var counted = 0;

        while (counted < days)
        {
            day = day.AddDays(1);
            if (IsWorkingDay(day))
            {
                counted++;
            }
        }

        return FromWallClock(At(day, timeOfDay));
    }

    public double WorkingMinutesBetween(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from)
        {
            return 0;
        }

        var start = ToWallClock(from);
        var end = ToWallClock(to);
        var day = DateOnly.FromDateTime(start);
        var lastDay = DateOnly.FromDateTime(end);
        var total = 0d;

        while (day <= lastDay)
        {
            if (IsWorkingDay(day))
            {
                var open = At(day, _windowStart);
                var close = At(day, _windowEnd);
                var effectiveStart = start > open ? start : open;
                var effectiveEnd = end < close ? end : close;

                if (effectiveEnd > effectiveStart)
                {
                    total += (effectiveEnd - effectiveStart).TotalMinutes;
                }
            }

            day = day.AddDays(1);
        }

        return total;
    }

    public double WorkingHoursBetween(DateTimeOffset from, DateTimeOffset to) =>
        WorkingMinutesBetween(from, to) / 60d;

    public double WorkingDaysBetween(DateTimeOffset from, DateTimeOffset to) =>
        WorkingMinutesBetween(from, to) / WorkingMinutesPerDay;

    private DateTime At(DateOnly day, TimeSpan timeOfDay) => day.ToDateTime(TimeOnly.MinValue).Add(timeOfDay);

    private DateTime NextWindowStart(DateTime wall)
    {
        var day = DateOnly.FromDateTime(wall).AddDays(1);

        while (!IsWorkingDay(day))
        {
            day = day.AddDays(1);
        }

        return At(day, _windowStart);
    }

    private DateTime ToWallClock(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, TimeZone).DateTime;

    private DateTimeOffset FromWallClock(DateTime wall)
    {
        var unspecified = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, TimeZone.GetUtcOffset(unspecified));
    }

    private static TimeZoneInfo ResolveTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            // "Arab Standard Time" is the Windows id for Asia/Riyadh.
            return TimeZoneInfo.FindSystemTimeZoneById("Arab Standard Time");
        }
    }
}
