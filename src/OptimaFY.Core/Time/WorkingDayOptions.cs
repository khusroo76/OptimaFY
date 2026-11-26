namespace OptimaFY.Core.Time;

/// <summary>
/// Working calendar configuration (BRD: Sunday-Thursday working week, KSA public holidays).
/// Bound from the "WorkingDay" configuration section of every service.
/// </summary>
public sealed class WorkingDayOptions
{
    public const string SectionName = "WorkingDay";

    /// <summary>IANA/Windows time zone id. KSA has no DST, so all arithmetic is offset-stable.</summary>
    public string TimeZoneId { get; set; } = "Asia/Riyadh";

    /// <summary>Working week. Friday and Saturday are the Saudi weekend.</summary>
    public string[] WorkingDays { get; set; } =
        ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday"];

    /// <summary>Working day window start (local time), inclusive. Bound from <c>WorkingDay:StartTime</c>.</summary>
    public string StartTime { get; set; } = "08:00";

    /// <summary>Working day window end (local time), exclusive. Bound from <c>WorkingDay:EndTime</c>.</summary>
    public string EndTime { get; set; } = "16:00";

    /// <summary>Public holidays (yyyy-MM-dd). Maintained per year in configuration.</summary>
    public string[] Holidays { get; set; } = [];

    /// <summary>21 working days to respond to an insufficiency (BRD §6.2).</summary>
    public int InsufficiencyWindowWorkingDays { get; set; } = 21;

    /// <summary>12 working hours validation target for a case (BRD §6.4).</summary>
    public double ValidationTargetWorkingHours { get; set; } = 12;

    /// <summary>Attempt 1 must be made within 8 working hours of the next working day (BRD §6.3).</summary>
    public double FirstAttemptWorkingHours { get; set; } = 8;
}
