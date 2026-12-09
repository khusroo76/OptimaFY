using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>
/// Insufficiency configuration: the house default agreement (used for customers without a profile),
/// the sweep cadence that keeps every clock moving, and the guard rail for attempt reminders.
/// </summary>
public sealed class InsufficiencyOptions
{
    public const string SectionName = "Insufficiency";

    /// <summary>How often the sweeper re-scores every open clock. Five minutes keeps the UI live.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Upper bound for one sweep pass, so a backlog cannot exhaust the process.</summary>
    public int SweepBatchSize { get; set; } = 500;

    /// <summary>Working days the applicant has to respond when no customer profile exists (BRD: 21).</summary>
    public int ResponseWindowWorkingDays { get; set; } = InsufficiencyPlan.ResponseWindowWorkingDays;

    public double GreenMaxWorkingDays { get; set; } = SlaThresholds.Insufficiency.GreenMax;

    public double AmberMaxWorkingDays { get; set; } = SlaThresholds.Insufficiency.AmberMax;

    public double RedMaxWorkingDays { get; set; } = SlaThresholds.Insufficiency.RedMax;

    public double PurpleMaxWorkingDays { get; set; } = SlaThresholds.Insufficiency.PurpleMax;

    public bool PauseWindowWhileReviewing { get; set; } = true;

    /// <summary>How many follow-up attempts the house plan makes (BRD: seven).</summary>
    public int AttemptCount { get; set; } = InsufficiencyPlan.MaxAttempts;

    /// <summary>The house offsets between attempts; empty means the BRD rhythm (1,3,3,3,3,1,1).</summary>
    public string AttemptDelays { get; set; } = string.Empty;

    /// <summary>The house unit for the window and the bands: <c>working-days</c>, <c>calendar-days</c>, hours.</summary>
    public string Unit { get; set; } = "working-days";

    /// <summary>The house working week; empty means <c>WorkingDay:WorkingDays</c>.</summary>
    public string WorkingWeek { get; set; } = string.Empty;

    /// <summary>
    /// The house follow-up plan, used for customers without an agreement: seven channels in order
    /// (BRD §6.3). All three messaging channels of the NotificationEngine are used by default.
    /// </summary>
    public string FollowUpChannels { get; set; } = InsufficiencyPlan.DefaultChannelPlan;

    /// <summary>Where follow-up evidence files are written, relative to the content root.</summary>
    public string EvidencePath { get; set; } = "evidence/insufficiencies";

    /// <summary>Largest single evidence file (BRD §9.3: 10 MB).</summary>
    public long MaxEvidenceBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>How many files a single follow-up attempt may keep.</summary>
    public int MaxEvidencePerAttempt { get; set; } = 10;

    /// <summary>Content types the evidence endpoint accepts (BRD §9.3: PDF, JPG, PNG).</summary>
    public string[] AllowedEvidenceTypes { get; set; } = ["image/jpeg", "image/png", "image/webp", "application/pdf"];

    /// <summary>
    /// Who hears about an expired response window (BRD §8: the Team Leader, on IMS). Empty disables the
    /// escalation message — the event is still published, so the IMS queue is never blind.
    /// </summary>
    public string? EscalationRecipient { get; set; }

    // --- Worklist (GET /api/insufficiencies/) -------------------------------------------------

    /// <summary>Page size used when the caller does not ask for one.</summary>
    public int DefaultPageSize { get; set; } = 25;

    /// <summary>Largest page a <em>paged</em> call may ask for; bigger requests are clamped.</summary>
    public int MaxPageSize { get; set; } = 200;

    /// <summary>
    /// How many rows one list call may evaluate. The worklist filters on derived values (band, remaining
    /// working days, next channel), which EF cannot translate, so the filtered set is loaded and finished
    /// in memory; a response that hits this cap reports <c>truncated: true</c>.
    /// </summary>
    public int MaxWorklistRows { get; set; } = 1000;

    /// <summary>Audit lines embedded in the 360 payload when the caller does not ask for a size.</summary>
    public int DefaultAuditPageSize { get; set; } = 50;

    /// <summary>The fallback agreement: the numbers above, identity "default".</summary>
    public InsufficiencySlaPolicy DefaultPolicy => new()
    {
        CustomerId = string.Empty,
        Name = InsufficiencySlaPolicy.DefaultName,
        ResponseWindowWorkingDays = ResponseWindowWorkingDays,
        Thresholds = new SlaThresholds(
            GreenMaxWorkingDays, AmberMaxWorkingDays, RedMaxWorkingDays, PurpleMaxWorkingDays),
        PauseWindowWhileReviewing = PauseWindowWhileReviewing,
        FollowUpChannels = FollowUpChannels,
        AttemptCount = AttemptCount,
        AttemptDelays = AttemptDelays,
        Unit = TatUnits.Parse(Unit, TatUnit.WorkingDays),
        WorkingWeek = WorkingWeek,
    };
}
