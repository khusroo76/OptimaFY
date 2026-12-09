namespace OptimaFY.Core.Domain.Insufficiency;

/// <summary>
/// The insufficiency statuses (BRD v1.3 §6 / validation slides). The last four are the closure states:
/// <see cref="Resolved"/> (corrections accepted), <see cref="Returned"/> (the applicant rejected the
/// shortcomings), <see cref="HandedToQa"/> (the 21 working days elapsed, BRD §6.5) and
/// <see cref="FulfilmentUnsuccessful"/> (the seven attempts ran out without a response).
/// </summary>
public enum InsufficiencyStatusId : byte
{
    Identified = 1,
    RaisedToApplicant = 2,
    FollowUp1Issued = 3,
    FollowUp2Issued = 4,
    ResponseReceived = 5,
    Resolved = 6,
    Returned = 7,
    FulfilmentUnsuccessful = 8,
    HandedToQa = 9,
}

public enum InsufficiencyType : byte
{
    MissingDocuments = 1,
    MissingData = 2,
    MissingDocumentAndData = 3,
}

public enum AttemptChannel : byte
{
    Email = 1,
    Sms = 2,
    Call = 3,
    WhatsApp = 4,
}

public static class AttemptChannels
{
    /// <summary>
    /// Channels the NotificationEngine can deliver on its own. A <see cref="AttemptChannel.Call"/> has no
    /// transport: an IMT agent performs it and records the outcome through the telephonic API.
    /// </summary>
    public static bool IsMessage(this AttemptChannel channel) =>
        channel is AttemptChannel.Email or AttemptChannel.Sms or AttemptChannel.WhatsApp;
}

/// <summary>
/// How an attempt ended. The answered/no-answer family comes from a telephone call, the bounced and
/// undelivered values from a provider; <see cref="Sent"/> and <see cref="DeliveryFailed"/> are written by
/// the engine from the notification outcome, so an automated attempt is logged without human input.
/// </summary>
public enum AttemptOutcome : byte
{
    Answered = 1,
    NoAnswer = 2,
    WrongNumber = 3,
    PromisedToSubmit = 4,
    EmailBounced = 5,
    SmsUndelivered = 6,
    Sent = 7,
    DeliveryFailed = 8,
}

public enum AttemptStatus : byte
{
    Scheduled = 1,
    Performed = 2,
    Suspended = 3,
    Cancelled = 4,
}


/// <summary>
/// One step of the seven-attempt plan: the channel used and how long after the <em>previous</em> step it
/// becomes due (BRD §6.3 is written as "3 working days after attempt N", so the delay is relative).
/// </summary>
public sealed record AttemptPlan(int AttemptNumber, AttemptChannel Channel, int DelayWorkingDays);

/// <summary>
/// The follow-up plan of one insufficiency: seven attempts, a channel per attempt and the timing rule of
/// BRD §6.3. The channel mix is data (all three messaging channels the NotificationEngine supports are
/// used by default) while the delays stay the BRD's.
/// </summary>
public static class InsufficiencyPlan
{
    public const int MaxAttempts = 7;

    public const int ResponseWindowWorkingDays = 21;

    /// <summary>The house mix: two emails, three calls, one SMS and one WhatsApp reminder (BRD §6.3).</summary>
    public static readonly IReadOnlyList<AttemptChannel> DefaultChannels =
    [
        AttemptChannel.Email,
        AttemptChannel.Email,
        AttemptChannel.Call,
        AttemptChannel.Call,
        AttemptChannel.Call,
        AttemptChannel.Sms,
        AttemptChannel.WhatsApp,
    ];

    /// <summary>Working days after the previous step; attempt 1 lands the next working day (BRD §6.3).</summary>
    private static readonly int[] Delays = [1, 3, 3, 3, 3, 1, 1];

    public static string DefaultChannelPlan => Format(DefaultChannels);

    /// <summary>The house plan as steps (kept for the workflow definitions, which iterate it).</summary>
    public static IReadOnlyList<AttemptPlan> Attempts => Steps();

    /// <summary>The house offsets for a plan of <paramref name="count"/> attempts.</summary>
    public static int[] DefaultDelaysFor(int count) =>
        count == Delays.Length
            ? Delays
            : Enumerable.Range(1, Math.Max(0, count)).Select(number => number == 1 ? 1 : 3).ToArray();

    public static IReadOnlyList<AttemptPlan> Steps(IEnumerable<AttemptChannel>? channels = null) =>
        Steps(channels, null);

    /// <summary>
    /// The plan as steps, with the attempt count and the offsets the customer agreed. Both are data now: the
    /// seven-attempt BRD plan is the default, not the rule (a customer may contract four attempts or twelve).
    /// </summary>
    public static IReadOnlyList<AttemptPlan> Steps(
        IEnumerable<AttemptChannel>? channels,
        IReadOnlyList<int>? delays)
    {
        var resolved = channels is null ? DefaultChannels : Resolve(channels);
        var offsets = delays is { Count: > 0 } ? delays.ToArray() : DefaultDelaysFor(resolved.Count);

        return resolved
            .Select((channel, index) => new AttemptPlan(
                index + 1,
                channel,
                index < offsets.Length ? Math.Max(0, offsets[index]) : 1))
            .ToArray();
    }

    public static AttemptPlan For(int attemptNumber, IEnumerable<AttemptChannel>? channels = null) =>
        For(attemptNumber, channels, null);

    public static AttemptPlan For(
        int attemptNumber,
        IEnumerable<AttemptChannel>? channels,
        IReadOnlyList<int>? delays)
    {
        var steps = Steps(channels, delays);

        if (attemptNumber < 1 || attemptNumber > steps.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(attemptNumber),
                attemptNumber,
                $"Attempt must be between 1 and {steps.Count}.");
        }

        return steps[attemptNumber - 1];
    }

    /// <summary>
    /// Reads a comma separated channel plan ("email,call,sms"). Unknown or empty entries are ignored, and a
    /// plan that is not seven attempts long degrades to the house default instead of stopping the follow-ups.
    /// </summary>
    public static IReadOnlyList<AttemptChannel> Parse(string? plan) => Parse(plan, MaxAttempts);

    public static IReadOnlyList<AttemptChannel> Parse(string? plan, int attempts)
    {
        if (string.IsNullOrWhiteSpace(plan))
        {
            return DefaultChannels;
        }

        var parsed = plan
            .Split([',', ';', ' ', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => Enum.TryParse<AttemptChannel>(token, ignoreCase: true, out var channel)
                ? (AttemptChannel?)channel
                : null)
            .Where(channel => channel is not null)
            .Select(channel => channel!.Value)
            .ToArray();

        return parsed.Length == attempts ? parsed : DefaultChannels;
    }

    public static string Format(IEnumerable<AttemptChannel> channels) =>
        string.Join(',', channels.Select(channel => channel.ToString().ToLowerInvariant()));

    /// <summary>
    /// True when the string is empty (use the house plan) or names exactly as many known channels as the plan
    /// has attempts. Guards the operator input, while <see cref="Parse"/> stays forgiving for stored data.
    /// </summary>
    public static bool IsValidChannelPlan(string? plan) => IsValidChannelPlan(plan, MaxAttempts);

    public static bool IsValidChannelPlan(string? plan, int attempts)
    {
        if (string.IsNullOrWhiteSpace(plan))
        {
            return true;
        }

        var tokens = plan.Split(
            [',', ';', ' ', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return tokens.Length == attempts
            && tokens.All(token =>
                Enum.TryParse<AttemptChannel>(token, ignoreCase: true, out var channel) && Enum.IsDefined(channel));
    }

    /// <summary>Validates an operator supplied plan; <c>null</c> means the plan is usable.</summary>
    public static string? Validate(IEnumerable<AttemptChannel>? channels) => Validate(channels, MaxAttempts);

    public static string? Validate(IEnumerable<AttemptChannel>? channels, int attempts)
    {
        if (channels is null)
        {
            return null;
        }

        var list = channels.ToArray();

        if (list.Length != attempts)
        {
            return $"A follow-up plan has exactly {attempts} attempts; {list.Length} were supplied.";
        }

        return list.Any(AttemptChannels.IsMessage)
            ? null
            : "A follow-up plan needs at least one email, SMS or WhatsApp attempt.";
    }

    /// <summary>Reads the offsets of a stored plan; empty or unusable input falls back to the house offsets.</summary>
    public static IReadOnlyList<int> ParseDelays(string? value, int attempts)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DefaultDelaysFor(attempts);
        }

        var offsets = value
            .Split([',', ';', ' ', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => int.TryParse(token, out var delay) ? (int?)delay : null)
            .Where(delay => delay is not null)
            .Select(delay => Math.Max(0, delay!.Value))
            .ToArray();

        return offsets.Length == attempts ? offsets : DefaultDelaysFor(attempts);
    }

    /// <summary>
    /// Kept lenient on purpose: a stored plan whose length no longer matches the attempt count must not stop
    /// the follow-ups, so the caller's count wins and the plan is truncated or padded by the caller.
    /// </summary>
    private static AttemptChannel[] Resolve(IEnumerable<AttemptChannel> channels) => channels.ToArray();

    public static bool IsTerminal(InsufficiencyStatusId status) =>
        status is InsufficiencyStatusId.Resolved
            or InsufficiencyStatusId.Returned
            or InsufficiencyStatusId.FulfilmentUnsuccessful
            or InsufficiencyStatusId.HandedToQa;

    private static readonly Dictionary<InsufficiencyStatusId, InsufficiencyStatusId[]> Allowed = new()
    {
        [InsufficiencyStatusId.Identified] =
        [
            InsufficiencyStatusId.RaisedToApplicant, InsufficiencyStatusId.FulfilmentUnsuccessful,
            InsufficiencyStatusId.HandedToQa,
        ],
        [InsufficiencyStatusId.RaisedToApplicant] =
        [
            InsufficiencyStatusId.FollowUp1Issued, InsufficiencyStatusId.ResponseReceived,
            InsufficiencyStatusId.Returned, InsufficiencyStatusId.FulfilmentUnsuccessful,
            InsufficiencyStatusId.HandedToQa,
        ],
        [InsufficiencyStatusId.FollowUp1Issued] =
        [
            InsufficiencyStatusId.FollowUp2Issued, InsufficiencyStatusId.ResponseReceived,
            InsufficiencyStatusId.Returned, InsufficiencyStatusId.FulfilmentUnsuccessful,
            InsufficiencyStatusId.HandedToQa,
        ],
        [InsufficiencyStatusId.FollowUp2Issued] =
        [
            InsufficiencyStatusId.ResponseReceived, InsufficiencyStatusId.Returned,
            InsufficiencyStatusId.FulfilmentUnsuccessful, InsufficiencyStatusId.HandedToQa,
        ],
        [InsufficiencyStatusId.ResponseReceived] =
        [
            InsufficiencyStatusId.Resolved, InsufficiencyStatusId.RaisedToApplicant,
            InsufficiencyStatusId.Returned, InsufficiencyStatusId.FulfilmentUnsuccessful,
            InsufficiencyStatusId.HandedToQa,
        ],
        [InsufficiencyStatusId.Resolved] = [],
        [InsufficiencyStatusId.Returned] = [],
        [InsufficiencyStatusId.FulfilmentUnsuccessful] = [],
        [InsufficiencyStatusId.HandedToQa] = [],
    };

    public static bool CanTransition(InsufficiencyStatusId from, InsufficiencyStatusId to) =>
        !IsTerminal(from) && Allowed.TryGetValue(from, out var tos) && tos.Contains(to);
}
