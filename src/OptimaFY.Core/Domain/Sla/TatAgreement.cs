using System.Text.Json;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Messaging;

namespace OptimaFY.Core.Domain.Sla;

/// <summary>
/// The complete TAT agreement of one customer: the case clock, the insufficiency clock and the follow-up
/// plan that runs inside it. This is the document a key account manager authors on the client and the only
/// thing the clocks read - a case never invents a target, a band or an attempt count of its own.
/// </summary>
/// <remarks>
/// <para>
/// Engines pin the agreement onto the artefact they own (the SLA timer, the insufficiency row) the moment
/// that artefact starts, so editing the agreement cannot rewrite a deadline the applicant has already been
/// told about. <see cref="ConfigurationVersion"/> travels with it so "which version was this case measured
/// under?" is answerable from the case alone.
/// </para>
/// <para>
/// A customer with no agreement runs on the house default (<see cref="Default"/>), which reproduces the BRD
/// numbers, so nothing fails for a missing row.
/// </para>
/// </remarks>
public sealed record TatAgreement
{
    public const int MinAttempts = 1;

    /// <summary>Guard rail: nobody chases an applicant twenty times for one missing document.</summary>
    public const int MaxAttempts = 20;

    public const string DefaultName = "default";

    /// <summary>The BRD §6.3 follow-up mix: two emails, three calls, one SMS, one WhatsApp.</summary>
    public const string DefaultFollowUpChannels = "email,email,call,call,call,sms,whatsapp";

    /// <summary>Empty for the house default; otherwise the normalized customer key.</summary>
    public string CustomerId { get; init; } = string.Empty;

    public string Name { get; init; } = DefaultName;

    /// <summary>The case clock: how long the desk may hold a case. Pauses while the applicant owes us something.</summary>
    public TatClockRule CaseClock { get; init; } = TatClockRule.CaseDefault;

    /// <summary>The clock the applicant is measured against while an insufficiency is open.</summary>
    public TatClockRule InsufficiencyClock { get; init; } = TatClockRule.InsufficiencyDefault;

    /// <summary>How many follow-up attempts the plan makes. Was the compile-time constant 7.</summary>
    public int InsufficiencyAttempts { get; init; } = 7;

    /// <summary>
    /// Working days between one attempt and the next, relative to the previous attempt. Its length is
    /// <see cref="InsufficiencyAttempts"/>, so a plan can never run out of offsets.
    /// </summary>
    public IReadOnlyList<int> AttemptDelaysDays { get; init; } = [1, 3, 3, 3, 3, 1, 1];

    /// <summary>Channel of each attempt, in order ("email,email,call,...").</summary>
    public string FollowUpChannels { get; init; } = DefaultFollowUpChannels;

    /// <summary>Whether the insufficiency clock stops while the corrections are under review.</summary>
    public bool PauseWindowWhileReviewing { get; init; } = true;

    /// <summary>The client configuration version this agreement was authored at (0 for the house default).</summary>
    public int ConfigurationVersion { get; init; }

    public bool IsDefault => CustomerId.Length == 0;

    /// <summary>The rule that drives one of the two clocks.</summary>
    public TatClockRule Clock(SlaKind kind) => kind == SlaKind.Validation ? CaseClock : InsufficiencyClock;

    /// <summary>The channels as values, falling back to the house mix when the stored plan is unusable.</summary>
    public IReadOnlyList<AttemptChannel> ResolvedChannels => ParseChannels(FollowUpChannels, InsufficiencyAttempts);

    /// <summary>The plan total in working days, which is what has to fit inside the response window.</summary>
    public int TotalPlanDays => AttemptDelaysDays.Sum(delay => Math.Max(0, delay));

    /// <summary>
    /// The response window expressed in days on a given working day length, so a customer who writes the
    /// window in hours is reconciled against a plan written in days.
    /// </summary>
    public double WindowInDays(double workingMinutesPerDay) =>
        InsufficiencyClock.Unit.IsDays()
            ? InsufficiencyClock.Target
            : InsufficiencyClock.Target * 60d / Math.Max(1d, workingMinutesPerDay);

    /// <summary>The channel of one attempt, 1-based; <c>null</c> past the end of the plan.</summary>
    public AttemptChannel? ChannelFor(int attemptNumber) =>
        attemptNumber >= 1 && attemptNumber <= ResolvedChannels.Count
            ? ResolvedChannels[attemptNumber - 1]
            : null;

    /// <summary>The delay before one attempt, 1-based, in working days.</summary>
    public int DelayFor(int attemptNumber) =>
        attemptNumber >= 1 && attemptNumber <= AttemptDelaysDays.Count
            ? Math.Max(0, AttemptDelaysDays[attemptNumber - 1])
            : 0;

    /// <summary>
    /// Validates the agreement as a whole. Returns <c>null</c> when it is usable, otherwise the first reason
    /// a key account manager has to fix - the same rule the API, the tests and the UI use.
    /// </summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "A TAT agreement needs a name.";
        }

        var caseError = CaseClock.Validate();

        if (caseError is not null)
        {
            return $"Case TAT: {caseError}";
        }

        var insuffError = InsufficiencyClock.Validate();

        if (insuffError is not null)
        {
            return $"Insufficiency TAT: {insuffError}";
        }

        if (InsufficiencyAttempts is < MinAttempts or > MaxAttempts)
        {
            return $"The follow-up plan makes between {MinAttempts} and {MaxAttempts} attempts; " +
                   $"{InsufficiencyAttempts} were configured.";
        }

        if (AttemptDelaysDays.Count != InsufficiencyAttempts)
        {
            return $"The follow-up plan needs {InsufficiencyAttempts} delays, one per attempt; " +
                   $"{AttemptDelaysDays.Count} were configured.";
        }

        if (AttemptDelaysDays.Any(delay => delay < 0))
        {
            return "A delay between two attempts cannot be negative.";
        }

        if (ResolvedChannels.Count != InsufficiencyAttempts)
        {
            return $"The follow-up plan names {InsufficiencyAttempts} channels, one per attempt, " +
                   $"e.g. '{DefaultFollowUpChannels}'.";
        }

        if (!ResolvedChannels.Any(channel => channel.IsMessage()))
        {
            return "A follow-up plan needs at least one email, SMS or WhatsApp attempt.";
        }

        // The plan has to fit inside the window, otherwise the last attempts are stranded: the old code let a
        // 10 day window run a 15 day plan and simply never made attempts 5 to 7.
        var windowDays = WindowInDays(workingMinutesPerDay: 480);

        if (TotalPlanDays > windowDays)
        {
            return $"The follow-up plan needs {TotalPlanDays} working days but the insufficiency window is " +
                   $"{Math.Round(windowDays, 2)} days; shorten the plan or widen the window.";
        }

        return null;
    }

    /// <summary>The house default, measured on <paramref name="week"/>: the BRD numbers.</summary>
    public static TatAgreement Default(WorkingWeek? week = null)
    {
        var resolved = week ?? WorkingWeek.MondayToFriday;

        return new TatAgreement
        {
            CustomerId = string.Empty,
            Name = DefaultName,
            CaseClock = TatClockRule.CaseDefault.WithWeek(resolved),
            InsufficiencyClock = TatClockRule.InsufficiencyDefault.WithWeek(resolved),
        };
    }

    /// <summary>Reads a stored plan; unknown tokens are dropped, never guessed.</summary>
    public static IReadOnlyList<AttemptChannel> ParseChannels(string? plan, int attempts)
    {
        if (string.IsNullOrWhiteSpace(plan))
        {
            return InsufficiencyPlan.DefaultChannels;
        }

        var parsed = plan
            .Split([',', ';', ' ', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => Enum.TryParse<AttemptChannel>(token, ignoreCase: true, out var channel)
                ? (AttemptChannel?)channel
                : null)
            .Where(channel => channel is not null)
            .Select(channel => channel!.Value)
            .ToArray();

        return parsed.Length == attempts ? parsed : InsufficiencyPlan.DefaultChannels;
    }

    public static string FormatChannels(IEnumerable<AttemptChannel> channels) =>
        string.Join(',', channels.Select(channel => channel.ToString().ToLowerInvariant()));

    public static string FormatDelays(IEnumerable<int> delays) =>
        string.Join(',', delays.Select(delay => Math.Max(0, delay).ToString()));

    public static IReadOnlyList<int> ParseDelays(string? value)
    {
        var defaults = new[] { 1, 3, 3, 3, 3, 1, 1 };

        if (string.IsNullOrWhiteSpace(value))
        {
            return defaults;
        }

        var delays = value
            .Split([',', ';', ' ', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => int.TryParse(token, out var delay) ? (int?)delay : null)
            .Where(delay => delay is not null)
            .Select(delay => Math.Max(0, delay!.Value))
            .ToArray();

        return delays.Length == 0 ? defaults : delays;
    }

    /// <summary>Normalizes a customer key so ' AC-100 ' and 'ac-100' address the same agreement.</summary>
    public static string NormalizeCustomerId(string? customerId) =>
        InsufficiencySlaPolicy.NormalizeCustomerId(customerId);

    /// <summary>The wire form used between OptimumCore and the clocks.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, EventSerializer.Options);

    public static TatAgreement? FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<TatAgreement>(json, EventSerializer.Options);
}
