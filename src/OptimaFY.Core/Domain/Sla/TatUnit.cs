namespace OptimaFY.Core.Domain.Sla;

/// <summary>
/// The unit a TAT (turn-around time) is expressed in. It answers two questions at once:
/// <list type="bullet">
/// <item>the <em>dimension</em> - hours or days, which is what the band thresholds and the target are counted in;</item>
/// <item>the <em>calendar</em> - working time (the configured working week and day window) or plain
/// calendar time (24/7, weekends included).</item>
/// </list>
/// A customer whose contract says "three calendar days" is measured with
/// <see cref="CalendarDays"/>; the same three days promised as "working days" are measured with
/// <see cref="WorkingDays"/>, so a Thursday insufficiency in a Sunday-Thursday week lands on Sunday
/// rather than Monday. Which of the two applies is a commercial fact the key account manager records
/// on the client, never something the engine assumes.
/// </summary>
public enum TatUnit : byte
{
    /// <summary>Elapsed hours inside the working week and the working day window (the BRD validation clock).</summary>
    WorkingHours = 1,

    /// <summary>Elapsed working days - the BRD insufficiency window counts these.</summary>
    WorkingDays = 2,

    /// <summary>Straight wall-clock hours, weekends and holidays included.</summary>
    CalendarHours = 3,

    /// <summary>Straight wall-clock days (a day is 24 hours), weekends and holidays included.</summary>
    CalendarDays = 4,
}

/// <summary>Parsing and formatting for <see cref="TatUnit"/>. The wire form is kebab-case.</summary>
public static class TatUnits
{
    public static readonly IReadOnlyList<TatUnit> All =
        [TatUnit.WorkingHours, TatUnit.WorkingDays, TatUnit.CalendarHours, TatUnit.CalendarDays];

    /// <summary>True when the unit is measured on the working calendar (week + day window + holidays).</summary>
    public static bool UsesWorkingCalendar(this TatUnit unit) =>
        unit is TatUnit.WorkingHours or TatUnit.WorkingDays;

    /// <summary>True when the unit counts hours; false when it counts days.</summary>
    public static bool IsHours(this TatUnit unit) =>
        unit is TatUnit.WorkingHours or TatUnit.CalendarHours;

    /// <summary>True when the unit counts days.</summary>
    public static bool IsDays(this TatUnit unit) => !unit.IsHours();

    /// <summary>The stable wire/UI code, e.g. <c>working-days</c>.</summary>
    public static string Code(this TatUnit unit) => unit switch
    {
        TatUnit.WorkingHours => "working-hours",
        TatUnit.WorkingDays => "working-days",
        TatUnit.CalendarHours => "calendar-hours",
        TatUnit.CalendarDays => "calendar-days",
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown TAT unit."),
    };

    /// <summary>The label the UI prints next to a target value.</summary>
    public static string Label(this TatUnit unit) => unit switch
    {
        TatUnit.WorkingHours => "working hours",
        TatUnit.WorkingDays => "working days",
        TatUnit.CalendarHours => "calendar hours",
        TatUnit.CalendarDays => "calendar days",
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown TAT unit."),
    };

    /// <summary>Tolerant parse: <c>working-days</c>, <c>workingdays</c>, <c>working_days</c> and <c>wd</c> all land.</summary>
    public static bool TryParse(string? value, out TatUnit unit)
    {
        unit = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var token = new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        switch (token)
        {
            case "workinghours" or "wh" or "hours" or "workinghour":
                unit = TatUnit.WorkingHours;
                return true;
            case "workingdays" or "wd" or "days" or "workingday":
                unit = TatUnit.WorkingDays;
                return true;
            case "calendarhours" or "ch" or "clockhours":
                unit = TatUnit.CalendarHours;
                return true;
            case "calendardays" or "cd" or "clockdays":
                unit = TatUnit.CalendarDays;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Parse with a fallback, so persisted data that predates a unit never throws.</summary>
    public static TatUnit Parse(string? value, TatUnit fallback = TatUnit.WorkingDays) =>
        TryParse(value, out var unit) ? unit : fallback;

    /// <summary>Validates an operator value; <c>null</c> means usable.</summary>
    public static string? Validate(string? value) =>
        TryParse(value, out _)
            ? null
            : $"A TAT unit is one of {string.Join(", ", All.Select(unit => unit.Code()))}.";
}
