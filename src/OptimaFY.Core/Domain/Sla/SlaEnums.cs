namespace OptimaFY.Core.Domain.Sla;

/// <summary>Traffic-light band used by both SLA clocks (validation slides).</summary>
public enum SlaBand : byte
{
    Green = 0,
    Amber = 1,
    Red = 2,
    Purple = 3,
    Black = 4,
}

public enum SlaKind : byte
{
    Validation = 1,
    Insufficiency = 2,
}

public enum SlaClockState : byte
{
    Running = 1,
    Paused = 2,
    Expired = 3,
    Closed = 4,
}

public enum SlaCompliance : byte
{
    WithinSla = 1,
    OutsideSla = 2,
}

/// <summary>
/// Band thresholds, inclusive on the upper bound: the boundary value belongs to the lower band
/// (7 h is green, 7 h 1 min is amber), matching the slide legends.
/// </summary>
public sealed record SlaThresholds(double GreenMax, double AmberMax, double RedMax, double PurpleMax)
{
    /// <summary>Validation SLA (working hours): 0-7 green, 7-12 amber, 13-24 red, 25-48 purple, 49+ black.</summary>
    public static readonly SlaThresholds Validation = new(7, 12, 24, 48);

    /// <summary>Insufficiency TAT (working days): 1-9 green, 10-13 amber, 14-17 red, 18-21 purple, 22+ black.</summary>
    public static readonly SlaThresholds Insufficiency = new(9, 13, 17, 21);

    public SlaBand Classify(double elapsed) => elapsed switch
    {
        _ when elapsed <= GreenMax => SlaBand.Green,
        _ when elapsed <= AmberMax => SlaBand.Amber,
        _ when elapsed <= RedMax => SlaBand.Red,
        _ when elapsed <= PurpleMax => SlaBand.Purple,
        _ => SlaBand.Black,
    };

    public static SlaThresholds For(SlaKind kind) => kind == SlaKind.Validation ? Validation : Insufficiency;
}
