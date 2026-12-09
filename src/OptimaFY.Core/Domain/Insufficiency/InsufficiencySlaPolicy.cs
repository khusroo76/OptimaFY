using OptimaFY.Core.Domain.Sla;

namespace OptimaFY.Core.Domain.Insufficiency;

/// <summary>
/// The service level agreement that drives an insufficiency clock. The BRD baseline is 21 working
/// days; a customer may negotiate a different window (and therefore different bands), which is why
/// the numbers are data, not constants.
/// </summary>
/// <remarks>
/// Thresholds are expressed in <b>working days</b> because the insufficiency clock counts days, while
/// the validation clock counts hours. Both clocks share <see cref="SlaThresholds"/> and
/// <see cref="SlaBand"/>, so the traffic-light colours mean the same thing in every screen.
/// </remarks>
public sealed record InsufficiencySlaPolicy
{
    public const int MinResponseWindowWorkingDays = 1;

    /// <summary>Guard rail: nobody negotiates a two month response window for missing documents.</summary>
    public const int MaxResponseWindowWorkingDays = 60;

    public const string DefaultName = "default";

    /// <summary>The BRD v1.3 baseline: 21 working days, 1-9 green, 10-13 amber, 14-17 red, 18-21 purple.</summary>
    public static InsufficiencySlaPolicy Standard { get; } = new();

    /// <summary>Empty for the house default; otherwise the normalized customer key.</summary>
    public string CustomerId { get; init; } = string.Empty;

    public string Name { get; init; } = DefaultName;

    public int ResponseWindowWorkingDays { get; init; } = InsufficiencyPlan.ResponseWindowWorkingDays;

    public SlaThresholds Thresholds { get; init; } = SlaThresholds.Insufficiency;

    /// <summary>
    /// While the applicant's corrections are under review the applicant cannot act, so the BRD
    /// suspends the window (BRD §6.2). Customers with a stricter contract may keep it running.
    /// </summary>
    public bool PauseWindowWhileReviewing { get; init; } = true;

    /// <summary>
    /// The channel mix of the follow-up attempts ("email,email,call,call,call,sms,whatsapp"). Empty means the
    /// house plan (<see cref="InsufficiencyPlan.DefaultChannelPlan"/>). It is snapshotted onto the
    /// insufficiency so a contract change never rewrites a plan that is already running.
    /// </summary>
    public string FollowUpChannels { get; init; } = string.Empty;

    /// <summary>
    /// How many follow-up attempts the plan makes. It used to be the compile-time constant 7; a customer may
    /// contract fewer or more, so the count travels with the agreement.
    /// </summary>
    public int AttemptCount { get; init; } = InsufficiencyPlan.MaxAttempts;

    /// <summary>
    /// Working days between one attempt and the next, relative to the previous one ("1,3,3,3,3,1,1"). Empty
    /// means the house offsets. Its length always matches <see cref="AttemptCount"/> once resolved.
    /// </summary>
    public string AttemptDelays { get; init; } = string.Empty;

    /// <summary>
    /// Dimension and calendar the window and the bands are counted in. <see cref="TatUnit.WorkingDays"/> is
    /// the BRD default; a customer may contract calendar days ("three clear days"), which is measured 24/7.
    /// </summary>
    public TatUnit Unit { get; init; } = TatUnit.WorkingDays;

    /// <summary>
    /// The working week the window is measured on, as CSV. Empty means the service's own week
    /// (<c>WorkingDay:WorkingDays</c>), which keeps a deployment's regional default when a customer names none.
    /// </summary>
    public string WorkingWeek { get; init; } = string.Empty;

    /// <summary>The resolved plan: the customer's mix when it is complete, otherwise the house default.</summary>
    public IReadOnlyList<AttemptChannel> ResolvedFollowUpChannels =>
        InsufficiencyPlan.Parse(FollowUpChannels, AttemptCount);

    /// <summary>The resolved offsets, one per attempt.</summary>
    public IReadOnlyList<int> ResolvedAttemptDelays =>
        InsufficiencyPlan.ParseDelays(AttemptDelays, AttemptCount);

    /// <summary>The week as a value, falling back to <paramref name="fallback"/> when the customer names none.</summary>
    public WorkingWeek ResolveWeek(WorkingWeek fallback) =>
        string.IsNullOrWhiteSpace(WorkingWeek) ? fallback : Sla.WorkingWeek.Parse(WorkingWeek, fallback);

    public bool IsDefault => CustomerId.Length == 0;

    /// <summary>Total working minutes the window represents on the configured calendar.</summary>
    public double WindowWorkingMinutes(double workingMinutesPerDay) =>
        ResponseWindowWorkingDays * workingMinutesPerDay;

    public SlaBand Classify(double elapsedWorkingDays) => Thresholds.Classify(elapsedWorkingDays);

    /// <summary>
    /// Validates the policy. Returns <c>null</c> when it is usable, otherwise a human readable reason
    /// (the API surfaces it as a validation error, the tests assert on the same rule).
    /// </summary>
    public string? Validate()
    {
        if (ResponseWindowWorkingDays is < MinResponseWindowWorkingDays or > MaxResponseWindowWorkingDays)
        {
            return
                $"Response window must be between {MinResponseWindowWorkingDays} and " +
                $"{MaxResponseWindowWorkingDays} working days.";
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            return "A service level agreement needs a name.";
        }

        var thresholds = Thresholds;

        if (thresholds.GreenMax <= 0)
        {
            return "The green threshold must be greater than zero.";
        }

        if (thresholds.GreenMax > thresholds.AmberMax
            || thresholds.AmberMax > thresholds.RedMax
            || thresholds.RedMax > thresholds.PurpleMax)
        {
            return "Band thresholds must ascend: green <= amber <= red <= purple.";
        }

        if (thresholds.PurpleMax > ResponseWindowWorkingDays)
        {
            return "The purple threshold cannot exceed the response window.";
        }

        if (AttemptCount is < TatAgreement.MinAttempts or > TatAgreement.MaxAttempts)
        {
            return
                $"The follow-up plan makes between {TatAgreement.MinAttempts} and {TatAgreement.MaxAttempts} " +
                $"attempts; {AttemptCount} were configured.";
        }

        if (!InsufficiencyPlan.IsValidChannelPlan(FollowUpChannels, AttemptCount))
        {
            return
                $"The follow-up plan must name {AttemptCount} channels, one per attempt, e.g. " +
                $"'{InsufficiencyPlan.DefaultChannelPlan}'.";
        }

        if (!ResolvedFollowUpChannels.Any(channel => channel.IsMessage()))
        {
            return "A follow-up plan needs at least one email, SMS or WhatsApp attempt.";
        }

        var weekError = Sla.WorkingWeek.Validate(WorkingWeek);

        if (weekError is not null)
        {
            return weekError;
        }

        var planDays = ResolvedAttemptDelays.Sum();

        if (!string.IsNullOrWhiteSpace(AttemptDelays) && DeclaredOffsetCount(AttemptDelays!) != AttemptCount)
        {
            return
                $"The follow-up plan declares {DeclaredOffsetCount(AttemptDelays!)} delays for {AttemptCount} " +
                "attempts; every attempt needs exactly one offset.";
        }

        // The plan has to fit the window: a plan that outlives the window strands its last attempts (the old
        // code let a 10 day window run a 15 day plan and simply never made attempts 5 to 7).
        if (Unit.IsDays() && planDays > ResponseWindowWorkingDays)
        {
            return
                $"The follow-up plan needs {planDays} days but the response window is " +
                $"{ResponseWindowWorkingDays}; shorten the plan or widen the window.";
        }

        return null;
    }

    /// <summary>
    /// The policy a customer's TAT agreement implies. This is the bridge that ends the double-banding: the
    /// case clocks and the insufficiency clock are fed from the same document, so the same insufficiency can
    /// no longer be red in one screen and purple in another.
    /// </summary>
    public static InsufficiencySlaPolicy FromTat(TatAgreement agreement, string? customerId = null)
    {
        var clock = agreement.InsufficiencyClock;

        return new InsufficiencySlaPolicy
        {
            CustomerId = NormalizeCustomerId(customerId ?? agreement.CustomerId),
            Name = agreement.Name,
            ResponseWindowWorkingDays = (int)Math.Max(MinResponseWindowWorkingDays, Math.Round(clock.Target)),
            Thresholds = clock.Thresholds,
            PauseWindowWhileReviewing = agreement.PauseWindowWhileReviewing,
            FollowUpChannels = TatAgreement.FormatChannels(agreement.ResolvedChannels),
            AttemptCount = agreement.InsufficiencyAttempts,
            AttemptDelays = TatAgreement.FormatDelays(agreement.AttemptDelaysDays),
            Unit = clock.Unit,
            WorkingWeek = clock.Week.ToCsv(),
        };
    }

    /// <summary>Counts the offsets an operator declared, without resolving them.</summary>
    private static int DeclaredOffsetCount(string value) =>
        value.Split([',', ';', ' ', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    /// <summary>Normalizes a customer key so ' AC-100 ' and 'ac-100' address the same agreement.</summary>
    public static string NormalizeCustomerId(string? customerId) =>
        string.IsNullOrWhiteSpace(customerId)
            ? string.Empty
            : customerId.Trim().ToLowerInvariant();
}
