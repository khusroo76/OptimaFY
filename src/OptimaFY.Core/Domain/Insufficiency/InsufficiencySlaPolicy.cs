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
    /// The channel mix of the seven follow-up attempts ("email,email,call,call,call,sms,whatsapp").
    /// Empty means the house plan (<see cref="InsufficiencyPlan.DefaultChannelPlan"/>). It is snapshotted
    /// onto the insufficiency so a contract change never rewrites a plan that is already running.
    /// </summary>
    public string FollowUpChannels { get; init; } = string.Empty;

    /// <summary>The resolved plan: the customer's mix when it is complete, otherwise the house default.</summary>
    public IReadOnlyList<AttemptChannel> ResolvedFollowUpChannels => InsufficiencyPlan.Parse(FollowUpChannels);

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

        if (!InsufficiencyPlan.IsValidChannelPlan(FollowUpChannels))
        {
            return
                $"The follow-up plan must name {InsufficiencyPlan.MaxAttempts} channels, e.g. " +
                $"'{InsufficiencyPlan.DefaultChannelPlan}'.";
        }

        return null;
    }

    /// <summary>Normalizes a customer key so ' AC-100 ' and 'ac-100' address the same agreement.</summary>
    public static string NormalizeCustomerId(string? customerId) =>
        string.IsNullOrWhiteSpace(customerId)
            ? string.Empty
            : customerId.Trim().ToLowerInvariant();
}
