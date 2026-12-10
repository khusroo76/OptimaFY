namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The four levels the hierarchy is fixed to. Names describe the PSV reading of the BRD; only the
/// depth is contractual, so a deployment may rename levels without a schema change.
/// <list type="bullet">
/// <item><see cref="Department"/> is a business function: Operations, Finance, IT.</item>
/// <item><see cref="Unit"/> is an office: India, UAE, KSA — the only level that owns a work calendar.</item>
/// <item><see cref="Team"/> is a working group inside an office: Data Entry, Validation, Verification.</item>
/// </list>
/// </summary>
public enum OrgUnitLevel
{
    Organization = 1,
    Department = 2,
    Unit = 3,
    Team = 4,
}

/// <summary>
/// A node of the organisation hierarchy: exactly four levels, one root, materialised path.
/// The invariants are numbered in <c>docs/wiki/13-OptimumCore.md</c> and enforced by
/// <c>OrgUnitService</c>; this type rejects the ones that must never be representable at all.
/// </summary>
public sealed class OrgUnit
{
    public const int MaxDepth = (int)OrgUnitLevel.Team;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Immutable business key; part of <see cref="Path"/>, so it can never change.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public OrgUnitLevel Level { get; private set; }

    public Guid? ParentId { get; private set; }

    /// <summary>Materialised path of codes, root included, trailing slash: <c>/HQ/OPS/IND/</c>.</summary>
    public string Path { get; private set; } = string.Empty;

    /// <summary>
    /// The office calendar. Set only on a <see cref="OrgUnitLevel.Unit"/>; <c>OrgUnitService</c> refuses a
    /// calendar on any other level and refuses a unit without one. The columns stay nullable so a tree
    /// created before the calendar existed can be migrated without a backfill.
    /// </summary>
    public string? CountryCode { get; private set; }

    public string? CityName { get; private set; }

    /// <summary>Canonical working week, in <c>WorkingWeek.ToCsv()</c> form: <c>sunday,monday,…</c>.</summary>
    public string? WorkingDaysCsv { get; private set; }

    public TimeOnly? WorkdayStartTime { get; private set; }

    public TimeOnly? WorkdayEndTime { get; private set; }

    /// <summary>Offset of the office's wall clock from UTC, in minutes: <c>180</c> is GMT+3.</summary>
    public int? GmtOffsetMinutes { get; private set; }

    public bool IsActive { get; private set; } = true;


    public Guid? LeaderAgentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public bool IsRoot => Level == OrgUnitLevel.Organization;

    /// <summary>U1/U2: only an office owns a calendar.</summary>
    public bool RequiresCalendar => Level == OrgUnitLevel.Unit;

    public bool HasCalendar =>
        CountryCode is not null
        && WorkingDaysCsv is not null
        && WorkdayStartTime is not null
        && WorkdayEndTime is not null
        && GmtOffsetMinutes is not null;

    /// <summary>
    /// U1/U4: writes the office calendar. <c>OrgUnitService</c> has already validated the country, the
    /// working week and the offset; this type only rejects what must never be representable at all.
    /// </summary>
    public void SetCalendar(
        string countryCode,
        string cityName,
        string workingDaysCsv,
        TimeOnly workdayStart,
        TimeOnly workdayEnd,
        int gmtOffsetMinutes)
    {
        if (workdayEnd <= workdayStart)
        {
            throw new InvalidOperationException(
                $"'{Code}' cannot end its working day at {workdayEnd:HH:mm} after starting at {workdayStart:HH:mm}.");
        }

        CountryCode = (countryCode ?? string.Empty).Trim().ToUpperInvariant();
        CityName = (cityName ?? string.Empty).Trim();
        WorkingDaysCsv = (workingDaysCsv ?? string.Empty).Trim().ToLowerInvariant();
        WorkdayStartTime = workdayStart;
        WorkdayEndTime = workdayEnd;
        GmtOffsetMinutes = gmtOffsetMinutes;
    }

    public void ClearCalendar()
    {
        CountryCode = null;
        CityName = null;
        WorkingDaysCsv = null;
        WorkdayStartTime = null;
        WorkdayEndTime = null;
        GmtOffsetMinutes = null;
    }

    /// <summary>U4: the local window shifted onto UTC, which is what a cross-border TAT clock compares against.</summary>
    public (TimeOnly Start, TimeOnly End) UtcWindow() =>
        HasCalendar
            ? ToUtc(WorkdayStartTime!.Value, WorkdayEndTime!.Value, GmtOffsetMinutes!.Value)
            : throw new InvalidOperationException($"'{Code}' has no office calendar.");

    /// <summary>
    /// Shifts a local window onto UTC by <paramref name="offsetMinutes"/>, wrapping the day instead of
    /// overflowing: a 08:00-16:00 day at GMT+3 reads 05:00-13:00 UTC, and one at GMT-5 reads 13:00-21:00 UTC.
    /// </summary>
    public static (TimeOnly Start, TimeOnly End) ToUtc(TimeOnly localStart, TimeOnly localEnd, int offsetMinutes) =>
        (Shift(localStart, offsetMinutes), Shift(localEnd, offsetMinutes));

    private static TimeOnly Shift(TimeOnly time, int offsetMinutes)
    {
        var minutes = time.Hour * 60 + time.Minute - offsetMinutes;
        var wrapped = ((minutes % 1440) + 1440) % 1440;

        return TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(wrapped));
    }

    /// <summary>True when this unit is <paramref name="candidate"/> or sits above it.</summary>
    public bool Contains(OrgUnit candidate) =>
        candidate.Path.StartsWith(Path, StringComparison.Ordinal);

    public static OrgUnit CreateRoot(string code, string name, DateTimeOffset now) => new()
    {
        Code = NormaliseCode(code),
        Name = RequireName(name),
        Level = OrgUnitLevel.Organization,
        ParentId = null,
        Path = $"/{NormaliseCode(code)}/",
        IsActive = true,
        CreatedAt = now,
    };

    /// <summary>H1/H3/H4: the level is the parent's plus one, and the deepest level has no children.</summary>
    public static OrgUnit CreateChild(string code, string name, OrgUnit parent, DateTimeOffset now)
    {
        if (parent.Level >= OrgUnitLevel.Team)
        {
            throw new InvalidOperationException(
                $"'{parent.Code}' is level {(int)parent.Level}; the hierarchy is {MaxDepth} levels deep.");
        }

        var normalised = NormaliseCode(code);

        return new OrgUnit
        {
            Code = normalised,
            Name = RequireName(name),
            Level = parent.Level + 1,
            ParentId = parent.Id,
            Path = $"{parent.Path}{normalised}/",
            IsActive = true,
            CreatedAt = now,
        };
    }

    public void Rename(string name) => Name = RequireName(name);

    /// <summary>H11: the caller has already proved the agent is an active member of this unit.</summary>
    public void SetLeader(Guid? leaderAgentId) => LeaderAgentId = leaderAgentId;

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        DeactivatedAt = now;
    }

    public void Activate()
    {
        IsActive = true;
        DeactivatedAt = null;
    }

    /// <summary>H4/H7: re-parenting keeps the level, so only a same-level parent is accepted.</summary>
    public void AttachTo(OrgUnit parent)
    {
        if (parent.Level + 1 != Level)
        {
            throw new InvalidOperationException(
                $"'{Code}' is level {(int)Level}; it can only hang from a level {(int)Level - 1} unit.");
        }

        ParentId = parent.Id;
        Path = $"{parent.Path}{Code}/";
    }

    /// <summary>H8: a descendant follows its ancestor by swapping the old path prefix.</summary>
    internal void Rebase(string oldPrefix, string newPrefix)
    {
        if (!Path.StartsWith(oldPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"'{Code}' does not live under '{oldPrefix}'.");
        }

        Path = string.Concat(newPrefix, Path.AsSpan(oldPrefix.Length));
    }

    internal static string NormaliseCode(string code) =>
        (code ?? string.Empty).Trim().ToUpperInvariant();

    private static string RequireName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();

        return trimmed.Length == 0
            ? throw new ArgumentException("An organisation unit needs a name.", nameof(name))
            : trimmed;
    }
}
