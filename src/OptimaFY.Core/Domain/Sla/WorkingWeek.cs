using OptimaFY.Core.Time;

namespace OptimaFY.Core.Domain.Sla;

/// <summary>
/// The working week a customer's TAT is measured against. The platform default comes from
/// <c>WorkingDay:WorkingDays</c>, but a customer may contract a different week (Sunday-Thursday in the
/// Kingdom, Monday-Friday for an international account, six days for a retail client), so the week travels
/// with the agreement instead of being a service-wide constant.
/// </summary>
/// <remarks>
/// The wire form is a comma separated list of day names in Sunday..Saturday order
/// (<c>"sunday,monday,tuesday,wednesday,thursday"</c>). <see cref="Parse"/> also accepts the shape an
/// operator types: <c>sun-thu</c>, <c>mon-fri</c>, <c>all</c>, and any order of names or three letter
/// abbreviations, so a typo in the ordering can never silently drop a day.
/// </remarks>
public sealed record WorkingWeek
{
    /// <summary>Sunday..Saturday, the order the canonical CSV is written in.</summary>
    public static readonly IReadOnlyList<DayOfWeek> WeekOrder =
    [
        DayOfWeek.Sunday,
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
    ];

    /// <summary>The Saudi business week (BRD §6): Sunday to Thursday.</summary>
    public static WorkingWeek SundayToThursday { get; } = new(
        [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday]);

    /// <summary>The international business week: Monday to Friday.</summary>
    public static WorkingWeek MondayToFriday { get; } = new(
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday]);

    /// <summary>Every day. What a calendar-unit TAT is measured on.</summary>
    public static WorkingWeek EveryDay { get; } = new(WeekOrder);

    private readonly HashSet<DayOfWeek> _days;

    public WorkingWeek(IEnumerable<DayOfWeek> days)
    {
        _days = days.Distinct().ToHashSet();

        if (_days.Count == 0)
        {
            throw new ArgumentException("A working week needs at least one working day.", nameof(days));
        }
    }

    public IReadOnlyCollection<DayOfWeek> Days => WeekOrder.Where(_days.Contains).ToArray();

    public int Count => _days.Count;

    public bool IsWorking(DayOfWeek day) => _days.Contains(day);

    /// <summary>Canonical CSV, Sunday..Saturday order.</summary>
    public string ToCsv() => string.Join(',', Days.Select(day => day.ToString().ToLowerInvariant()));

    /// <summary>
    /// Parses a working week. Unknown tokens are ignored and an empty result falls back, so a persisted
    /// value that no longer parses degrades to the caller's default instead of throwing mid-clock.
    /// </summary>
    public static WorkingWeek Parse(string? value, WorkingWeek? fallback = null)
    {
        fallback ??= MondayToFriday;

        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var days = new HashSet<DayOfWeek>();
        var separators = new[] { ',', ';', '|', ' ', '/' };

        var tokens = value.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // "every day" and "all days" are two tokens; the joined form is what names the whole week.
        if (IsAllToken(string.Concat(tokens)))
        {
            return EveryDay;
        }

        foreach (var raw in tokens)
        {
            if (IsAllToken(raw))
            {
                return EveryDay;
            }

            var range = raw.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (range.Length == 2 && TryDay(range[0], out var from) && TryDay(range[1], out var to))
            {
                var start = WeekOrder.ToList().IndexOf(from);
                var end = WeekOrder.ToList().IndexOf(to);

                for (var index = start; ; index = (index + 1) % WeekOrder.Count)
                {
                    days.Add(WeekOrder[index]);

                    if (index == end || days.Count == WeekOrder.Count)
                    {
                        break;
                    }
                }

                continue;
            }

            if (TryDay(raw, out var day))
            {
                days.Add(day);
            }
        }

        return days.Count == 0 ? fallback : new WorkingWeek(days);
    }

    /// <summary>Null when the value is usable (empty means "use the default"), otherwise a reason.</summary>
    public static string? Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var tokens = value.Split(
            [',', ';', '|', ' ', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var recognised = tokens.Any(token =>
            IsAllToken(token)
            || TryDay(token, out _)
            || token.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .All(part => TryDay(part, out _)));

        return recognised
            ? null
            : "A working week names at least one day, e.g. 'sunday,monday,tuesday,wednesday,thursday'.";
    }

    /// <summary>The week a service is configured with, used as the default for agreements that name none.</summary>
    public static WorkingWeek From(WorkingDayOptions options)
    {
        if (options.WorkingDays is not { Length: > 0 } names)
        {
            return MondayToFriday;
        }

        var days = names
            .Select(name => Enum.TryParse<DayOfWeek>(name, ignoreCase: true, out var day) ? day : (DayOfWeek?)null)
            .Where(day => day is not null)
            .Select(day => day!.Value)
            .ToArray();

        return days.Length == 0 ? MondayToFriday : new WorkingWeek(days);
    }

    private static bool IsAllToken(string token) =>
        token.Equals("all", StringComparison.OrdinalIgnoreCase)
        || token.Equals("everyday", StringComparison.OrdinalIgnoreCase)
        || token.Equals("daily", StringComparison.OrdinalIgnoreCase);

    private static bool TryDay(string token, out DayOfWeek day)
    {
        day = default;

        var letters = new string((token ?? string.Empty).Where(char.IsLetter).ToArray());

        if (letters.Length < 3)
        {
            // A bare "t" is ambiguous (Tuesday/Thursday) and a bare "s" more so: require three letters.
            return false;
        }

        foreach (var candidate in WeekOrder)
        {
            var name = candidate.ToString();

            if (name.StartsWith(letters, StringComparison.OrdinalIgnoreCase))
            {
                day = candidate;
                return true;
            }
        }

        return false;
    }
}
