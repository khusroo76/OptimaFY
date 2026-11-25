namespace OptimaFY.Core.Domain.Insufficiency;

/// <summary>The eight insufficiency statuses (BRD v1.3 §6 / validation slides).</summary>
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
}

public enum AttemptOutcome : byte
{
    Answered = 1,
    NoAnswer = 2,
    WrongNumber = 3,
    PromisedToSubmit = 4,
    EmailBounced = 5,
    SmsUndelivered = 6,
}

public enum AttemptStatus : byte
{
    Scheduled = 1,
    Performed = 2,
    Suspended = 3,
    Cancelled = 4,
}

/// <summary>The seven contact attempts and their channels/offsets (BRD §6.3).</summary>
public sealed record AttemptPlan(int AttemptNumber, AttemptChannel Channel, int OffsetWorkingDays);

public static class InsufficiencyPlan
{
    /// <summary>
    /// Attempt 1 the next working day (within 8 working hours), attempt 2 three working days later,
    /// then two more calls three working days apart, then two SMS one working day apart:
    /// Email, Email, Call, Call, Call, SMS, SMS over 14 working days (buffer to the 21 working day window).
    /// </summary>
    public static readonly IReadOnlyList<AttemptPlan> Attempts =
    [
        new(1, AttemptChannel.Email, 0),
        new(2, AttemptChannel.Email, 3),
        new(3, AttemptChannel.Call, 3),
        new(4, AttemptChannel.Call, 3),
        new(5, AttemptChannel.Call, 3),
        new(6, AttemptChannel.Sms, 1),
        new(7, AttemptChannel.Sms, 1),
    ];

    public const int MaxAttempts = 7;

    public const int ResponseWindowWorkingDays = 21;

    public static AttemptPlan For(int attemptNumber) =>
        Attempts.FirstOrDefault(a => a.AttemptNumber == attemptNumber)
        ?? throw new ArgumentOutOfRangeException(nameof(attemptNumber), attemptNumber, "Attempt must be between 1 and 7.");

    public static bool IsTerminal(InsufficiencyStatusId status) =>
        status is InsufficiencyStatusId.Resolved
            or InsufficiencyStatusId.Returned
            or InsufficiencyStatusId.FulfilmentUnsuccessful;

    private static readonly Dictionary<InsufficiencyStatusId, InsufficiencyStatusId[]> Allowed = new()
    {
        [InsufficiencyStatusId.Identified] = [InsufficiencyStatusId.RaisedToApplicant, InsufficiencyStatusId.FulfilmentUnsuccessful],
        [InsufficiencyStatusId.RaisedToApplicant] =
        [
            InsufficiencyStatusId.FollowUp1Issued, InsufficiencyStatusId.ResponseReceived,
            InsufficiencyStatusId.Returned, InsufficiencyStatusId.FulfilmentUnsuccessful,
        ],
        [InsufficiencyStatusId.FollowUp1Issued] =
        [
            InsufficiencyStatusId.FollowUp2Issued, InsufficiencyStatusId.ResponseReceived,
            InsufficiencyStatusId.Returned, InsufficiencyStatusId.FulfilmentUnsuccessful,
        ],
        [InsufficiencyStatusId.FollowUp2Issued] =
        [
            InsufficiencyStatusId.ResponseReceived, InsufficiencyStatusId.Returned,
            InsufficiencyStatusId.FulfilmentUnsuccessful,
        ],
        [InsufficiencyStatusId.ResponseReceived] =
        [
            InsufficiencyStatusId.Resolved, InsufficiencyStatusId.RaisedToApplicant,
            InsufficiencyStatusId.Returned, InsufficiencyStatusId.FulfilmentUnsuccessful,
        ],
        [InsufficiencyStatusId.Resolved] = [],
        [InsufficiencyStatusId.Returned] = [],
        [InsufficiencyStatusId.FulfilmentUnsuccessful] = [],
    };

    public static bool CanTransition(InsufficiencyStatusId from, InsufficiencyStatusId to) =>
        !IsTerminal(from) && Allowed.TryGetValue(from, out var tos) && tos.Contains(to);
}
