using OptimaFY.Core.Domain.Cases;

namespace OptimaFY.Core.Domain.Sla;

/// <summary>
/// One TAT clock as the customer agreed it: the unit it is measured in, the target (the promise), the
/// traffic-light bands, the working week it runs on and - the part the engine used to hard-code - the
/// stages during which the clock must <b>pause</b>.
/// </summary>
/// <remarks>
/// <para>
/// A pause rule is generic on purpose. A clock pauses while the case sits in a stage it names and resumes
/// the moment the case leaves it, so the same mechanism expresses "suspend the case clock while the
/// applicant owes us documents", "keep the insufficiency clock stopped while the corrections are being
/// reviewed" and any future stage a client negotiates - without a code change per stage.
/// </para>
/// <para>
/// Targets and bands are in <see cref="Unit"/>. Elapsed time is always read from a calendar, never from a
/// wall-clock subtraction, so a clock that pauses for a week still knows exactly how much of its budget was
/// consumed before the pause (<see cref="OptimaFY.Core.Time.WorkingTimeClock"/>).
/// </para>
/// </remarks>
public sealed record TatClockRule
{
    /// <summary>Which clock this rule drives.</summary>
    public SlaKind Kind { get; init; } = SlaKind.Validation;

    /// <summary>Dimension (hours/days) and calendar (working/calendar) of the target and the bands.</summary>
    public TatUnit Unit { get; init; } = TatUnit.WorkingHours;

    /// <summary>The promised turn-around time, in <see cref="Unit"/>.</summary>
    public double Target { get; init; } = 12;

    /// <summary>The week the clock counts on. Ignored by the calendar units, which run 24/7.</summary>
    public WorkingWeek Week { get; init; } = WorkingWeek.MondayToFriday;

    /// <summary>Green / amber / red / purple upper bounds, in <see cref="Unit"/>.</summary>
    public SlaThresholds Thresholds { get; init; } = SlaThresholds.Validation;

    /// <summary>Stages during which the clock is stopped. Leaving the stage resumes it from the remainder.</summary>
    public IReadOnlyList<CaseStage> PauseStages { get; init; } = [];

    /// <summary>True when the clock must be paused in <paramref name="stage"/>.</summary>
    public bool PausesOn(CaseStage stage) => PauseStages.Contains(stage);

    /// <summary>The pause rule as stored and transported: comma separated stage names.</summary>
    public string PauseStagesCsv => FormatStages(PauseStages);

    /// <summary>The house validation clock: 12 working hours, paused while an insufficiency is open.</summary>
    public static TatClockRule CaseDefault => new()
    {
        Kind = SlaKind.Validation,
        Unit = TatUnit.WorkingHours,
        Target = 12,
        Thresholds = SlaThresholds.Validation,
        PauseStages = [CaseStage.Pending],
    };

    /// <summary>The house insufficiency clock: 21 working days, stopped while the corrections are reviewed.</summary>
    public static TatClockRule InsufficiencyDefault => new()
    {
        Kind = SlaKind.Insufficiency,
        Unit = TatUnit.WorkingDays,
        Target = 21,
        Thresholds = SlaThresholds.Insufficiency,
        PauseStages = [CaseStage.UnderReview],
    };

    /// <summary>Same rule measured against another week (the service default, or a customer's own).</summary>
    public TatClockRule WithWeek(WorkingWeek week) => this with { Week = week };

    /// <summary>Parses a stage CSV; unknown tokens are skipped so an old agreement still loads.</summary>
    public static IReadOnlyList<CaseStage> ParseStages(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var separators = new[] { ',', ';', '|', ' ', '/' };

        return value
            .Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => Enum.TryParse<CaseStage>(token, ignoreCase: true, out var stage)
                ? (CaseStage?)stage
                : null)
            .Where(stage => stage is not null)
            .Select(stage => stage!.Value)
            .Distinct()
            .ToArray();
    }

    public static string FormatStages(IEnumerable<CaseStage>? stages) =>
        string.Join(',', (stages ?? []).Distinct().Select(stage => stage.ToString().ToLowerInvariant()));

    /// <summary>Null when the rule is usable, otherwise a human readable reason.</summary>
    public string? Validate()
    {
        if (!Enum.IsDefined(Unit))
        {
            return "A TAT unit must be working or calendar hours/days.";
        }

        if (Target <= 0)
        {
            return $"The {Kind} TAT target must be greater than zero {Unit.Label()}.";
        }

        if (Unit.UsesWorkingCalendar() && Week.Count == 0)
        {
            return "A working-time TAT needs at least one working day in its week.";
        }

        var bands = Thresholds;

        if (bands.GreenMax <= 0)
        {
            return "The green threshold must be greater than zero.";
        }

        if (bands.GreenMax > bands.AmberMax || bands.AmberMax > bands.RedMax || bands.RedMax > bands.PurpleMax)
        {
            return "Band thresholds must ascend: green <= amber <= red <= purple.";
        }

        if (bands.PurpleMax < Target)
        {
            return "The purple threshold cannot sit before the TAT target.";
        }

        return null;
    }
}
