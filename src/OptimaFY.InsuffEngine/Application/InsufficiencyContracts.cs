using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>Mirror of the CaseEngine event we consume (same JSON shape, no shared assembly).</summary>
/// <remarks>
/// <c>CustomerId</c> is optional so a producer that predates per-customer service levels still
/// deserializes; such insufficiencies simply run on the house default agreement. The contact fields are
/// optional for the same reason: without them the follow-ups stay on the IMT worklist instead of being
/// sent automatically.
/// </remarks>
public sealed record CaseInsufficiencyMarkedEvent(
    Guid CaseId,
    string Reason,
    string? OwnerAgentId,
    DateTimeOffset RaisedAt,
    string? CustomerId = null,
    string? ApplicantEmail = null,
    string? ApplicantPhone = null,
    string? ApplicantName = null,
    string? Locale = null);

/// <summary>Mirror of the CaseEngine corrections event (published when corrections are submitted/rejected).</summary>
public sealed record CaseCorrectionsEvent(Guid CaseId, string? Reason, DateTimeOffset At);

/// <summary>Published on fy.insuff.events whenever an insufficiency changes.</summary>
public sealed record InsufficiencyEventPayload(
    Guid CaseId,
    Guid InsufficiencyId,
    string? CustomerId,
    InsufficiencyType Type,
    InsufficiencyStatusId Status,
    SlaBand Band,
    SlaClockState ClockState,
    double ElapsedWorkingDays,
    double RemainingWorkingDays,
    int AttemptCount,
    DateTimeOffset? NextAttemptDueAt,
    DateTimeOffset WindowEndsAt,
    string? Reason);

/// <summary>Live view of one insufficiency clock: what is left, which colour, what comes next.</summary>
public sealed record InsufficiencyClockResponse(
    Guid InsufficiencyId,
    Guid CaseId,
    string ReferenceNumber,
    string? CustomerId,
    string SlaProfile,
    bool UsesDefaultProfile,
    InsufficiencyStatusId Status,
    SlaClockState State,
    SlaBand Band,
    double ElapsedWorkingDays,
    double RemainingWorkingDays,
    double RemainingWorkingHours,
    double RemainingWorkingMinutes,
    double PercentUsed,
    int ResponseWindowWorkingDays,
    SlaThresholds Thresholds,
    DateTimeOffset StartedAt,
    DateTimeOffset WindowEndsAt,
    bool Expired,
    DateTimeOffset? PausedAt,
    DateTimeOffset? ClosedAt,
    int? NextAttemptNumber,
    DateTimeOffset? NextAttemptDueAt,
    int AttemptsRemaining,
    DateTimeOffset EvaluatedAt,
    AttemptChannel? NextAttemptChannel = null,
    IReadOnlyList<AttemptChannel>? FollowUpPlan = null,
    int EvidenceCount = 0,
    TatUnit Unit = TatUnit.WorkingDays,
    int AttemptLimit = InsufficiencyPlan.MaxAttempts)
{
    public static InsufficiencyClockResponse From(Insufficiency insufficiency, InsufficiencyClock clock) => new(
        insufficiency.Id,
        insufficiency.CaseId,
        insufficiency.ReferenceNumber,
        insufficiency.CustomerId,
        insufficiency.SlaProfileName,
        insufficiency.IsDefaultProfile,
        insufficiency.Status,
        clock.State,
        clock.Band,
        clock.ElapsedWorkingDays,
        clock.RemainingWorkingDays,
        clock.RemainingWorkingHours,
        clock.RemainingWorkingMinutes,
        clock.PercentUsed,
        insufficiency.ResponseWindowWorkingDays,
        insufficiency.Thresholds,
        clock.StartedAt,
        clock.WindowEndsAt,
        clock.Expired,
        clock.PausedAt,
        clock.ClosedAt,
        clock.NextAttemptNumber,
        clock.NextAttemptDueAt,
        clock.AttemptsRemaining,
        insufficiency.LastEvaluatedAt,
        clock.NextAttemptChannel,
        clock.FollowUpPlan,
        clock.EvidenceCount,
        insufficiency.Unit,
        insufficiency.AttemptLimit);
}

/// <summary>One piece of evidence kept against a follow-up attempt.</summary>
public sealed record InsufficiencyEvidenceResponse(
    Guid Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsImage,
    string? Notes,
    string UploadedBy,
    DateTimeOffset UploadedAt)
{
    public static InsufficiencyEvidenceResponse From(FollowUpEvidence evidence) => new(
        evidence.Id,
        evidence.FileName,
        evidence.ContentType,
        evidence.SizeBytes,
        evidence.IsImage,
        evidence.Notes,
        evidence.UploadedBy,
        evidence.UploadedAt);
}

/// <summary>One line of the follow-up log: the attempt plus what was sent and what was kept.</summary>
public sealed record InsufficiencyAttemptResponse(
    int AttemptNumber,
    AttemptChannel Channel,
    AttemptStatus Status,
    AttemptOutcome? Outcome,
    DateTimeOffset? ScheduledFor,
    DateTimeOffset? PerformedAt,
    string? PerformedBy,
    string? Notes,
    string? Recipient = null,
    Guid? NotificationId = null,
    string? TemplateKey = null,
    string? ProviderMessageId = null,
    bool EvidenceRequested = false,
    string? CalledNumber = null,
    int? CallDurationSeconds = null,
    IReadOnlyList<InsufficiencyEvidenceResponse>? Evidence = null)
{
    public static InsufficiencyAttemptResponse From(InsufficiencyAttempt attempt) => new(
        attempt.AttemptNumber,
        attempt.Channel,
        attempt.Status,
        attempt.Outcome,
        attempt.ScheduledFor,
        attempt.PerformedAt,
        attempt.PerformedBy,
        attempt.Notes,
        attempt.Recipient,
        attempt.NotificationId,
        attempt.TemplateKey,
        attempt.ProviderMessageId,
        attempt.EvidenceRequested,
        attempt.CalledNumber,
        attempt.CallDurationSeconds,
        attempt.Evidence
            .OrderBy(evidence => evidence.UploadedAt)
            .Select(InsufficiencyEvidenceResponse.From)
            .ToArray());
}

public sealed record InsufficiencyAttemptPayload(
    Guid CaseId,
    Guid InsufficiencyId,
    int AttemptNumber,
    AttemptChannel Channel,
    AttemptOutcome Outcome,
    string PerformedBy,
    DateTimeOffset PerformedAt,
    int AttemptsRemaining);

/// <summary>Published by the sweep when the next planned contact attempt becomes due.</summary>
public sealed record InsufficiencyAttemptDuePayload(
    Guid CaseId,
    Guid InsufficiencyId,
    string? CustomerId,
    int AttemptNumber,
    AttemptChannel Channel,
    DateTimeOffset DueAt,
    DateTimeOffset WindowEndsAt,
    double RemainingWorkingDays,
    int AttemptsRemaining);

public sealed record InsufficiencyResponse(
    Guid Id,
    Guid CaseId,
    string ReferenceNumber,
    string? CustomerId,
    InsufficiencyType Type,
    string Reason,
    InsufficiencyStatusId Status,
    DateTimeOffset RaisedAt,
    DateTimeOffset WindowEndsAt,
    DateTimeOffset? ResolvedAt,
    int AttemptCount,
    DateTimeOffset? NextAttemptDueAt,
    bool IsOpen,
    InsufficiencyClockResponse Clock,
    IReadOnlyList<InsufficiencyAttemptResponse> Attempts,
    string? ApplicantEmail = null,
    string? ApplicantPhone = null,
    string? Locale = null,
    IReadOnlyList<AttemptChannel>? FollowUpPlan = null,
    int EvidenceCount = 0,
    string? ApplicantName = null,
    string? AssignedTo = null,
    DateTimeOffset? AssignedAt = null,
    string? AssignedBy = null,
    InsufficiencyMark Mark = InsufficiencyMark.None,
    string? MarkNote = null,
    DateTimeOffset? MarkedAt = null,
    string? MarkedBy = null)
{
    public static InsufficiencyResponse From(
        Insufficiency insufficiency,
        DateTimeOffset now,
        IWorkingDayCalendar calendar) => new(
        insufficiency.Id,
        insufficiency.CaseId,
        insufficiency.ReferenceNumber,
        insufficiency.CustomerId,
        insufficiency.Type,
        insufficiency.Reason,
        insufficiency.Status,
        insufficiency.RaisedAt,
        insufficiency.WindowEndsAt,
        insufficiency.ResolvedAt,
        insufficiency.AttemptCount,
        insufficiency.NextAttemptDueAt,
        insufficiency.IsOpen,
        InsufficiencyClockResponse.From(insufficiency, insufficiency.ReadClock(now, calendar)),
        insufficiency.Attempts
            .OrderBy(attempt => attempt.AttemptNumber)
            .Select(InsufficiencyAttemptResponse.From)
            .ToArray(),
        insufficiency.ApplicantEmail,
        insufficiency.ApplicantPhone,
        insufficiency.Locale,
        insufficiency.FollowUpChannels,
        insufficiency.EvidenceCount,
        insufficiency.ApplicantName,
        insufficiency.AssignedTo,
        insufficiency.AssignedAt,
        insufficiency.AssignedBy,
        insufficiency.Mark,
        insufficiency.MarkNote,
        insufficiency.MarkedAt,
        insufficiency.MarkedBy);
}

/// <summary>
/// The follow-up log of one insufficiency: the plan it runs on, every attempt with its channel, outcome,
/// recipient, provider reference and the evidence that was kept (§6.3 / §6.4).
/// </summary>
public sealed record InsufficiencyFollowUpLogResponse(
    Guid InsufficiencyId,
    Guid CaseId,
    string ReferenceNumber,
    InsufficiencyStatusId Status,
    DateTimeOffset WindowEndsAt,
    int AttemptCount,
    int AttemptsRemaining,
    DateTimeOffset? NextAttemptDueAt,
    AttemptChannel? NextAttemptChannel,
    IReadOnlyList<AttemptChannel> Plan,
    int EvidenceCount,
    IReadOnlyList<InsufficiencyAttemptResponse> Entries)
{
    public static InsufficiencyFollowUpLogResponse From(Insufficiency insufficiency) => new(
        insufficiency.Id,
        insufficiency.CaseId,
        insufficiency.ReferenceNumber,
        insufficiency.Status,
        insufficiency.WindowEndsAt,
        insufficiency.AttemptCount,
        insufficiency.AttemptsRemaining,
        insufficiency.NextAttemptDueAt,
        insufficiency.NextAttemptPlan?.Channel,
        insufficiency.FollowUpChannels,
        insufficiency.EvidenceCount,
        insufficiency.Attempts
            .OrderBy(attempt => attempt.AttemptNumber)
            .Select(InsufficiencyAttemptResponse.From)
            .ToArray());
}

/// <summary>Body of the per-customer service level upsert; the customer key is the route value.</summary>
public sealed record InsufficiencySlaProfileInput(
    string Name,
    int ResponseWindowWorkingDays,
    double GreenMaxWorkingDays,
    double AmberMaxWorkingDays,
    double RedMaxWorkingDays,
    double PurpleMaxWorkingDays,
    bool PauseWindowWhileReviewing = true,
    string? FollowUpChannels = null,
    int? AttemptCount = null,
    IReadOnlyList<int>? AttemptDelays = null,
    string? Unit = null,
    string? WorkingWeek = null)
{
    public InsufficiencySlaPolicy ToPolicy(string customerId) => new()
    {
        CustomerId = InsufficiencySlaPolicy.NormalizeCustomerId(customerId),
        Name = Name?.Trim() ?? string.Empty,
        ResponseWindowWorkingDays = ResponseWindowWorkingDays,
        Thresholds = new SlaThresholds(
            GreenMaxWorkingDays, AmberMaxWorkingDays, RedMaxWorkingDays, PurpleMaxWorkingDays),
        PauseWindowWhileReviewing = PauseWindowWhileReviewing,
        FollowUpChannels = FollowUpChannels?.Trim() ?? string.Empty,
        AttemptCount = AttemptCount ?? InsufficiencyPlan.MaxAttempts,
        AttemptDelays = AttemptDelays is { Count: > 0 }
            ? string.Join(',', AttemptDelays.Select(delay => Math.Max(0, delay)))
            : string.Empty,
        Unit = TatUnits.Parse(Unit, TatUnit.WorkingDays),
        WorkingWeek = WorkingWeek?.Trim() ?? string.Empty,
    };
}

public sealed record InsufficiencySlaProfileResponse(
    Guid Id,
    string CustomerId,
    string Name,
    int ResponseWindowWorkingDays,
    SlaThresholds Thresholds,
    bool PauseWindowWhileReviewing,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<AttemptChannel>? FollowUpPlan = null,
    int AttemptCount = InsufficiencyPlan.MaxAttempts,
    IReadOnlyList<int>? AttemptDelays = null,
    TatUnit Unit = TatUnit.WorkingDays,
    string WorkingWeek = "")
{
    public static InsufficiencySlaProfileResponse From(InsufficiencySlaProfile profile) => new(
        profile.Id,
        profile.CustomerId,
        profile.Name,
        profile.ResponseWindowWorkingDays,
        profile.Thresholds,
        profile.PauseWindowWhileReviewing,
        profile.IsActive,
        profile.CreatedAt,
        profile.UpdatedAt,
        InsufficiencyPlan.Parse(profile.FollowUpChannelPlan, profile.AttemptCount),
        profile.AttemptCount,
        InsufficiencyPlan.ParseDelays(profile.AttemptDelays, profile.AttemptCount),
        profile.Unit,
        profile.WorkingWeek);
}

/// <summary>What one sweep pass did; surfaced by the manual trigger and logged by the scheduler.</summary>
public sealed record InsufficiencySweepResult(
    int Evaluated,
    int BandChanges,
    int Expired,
    int AttemptsDue,
    int ExpiredToQa = 0,
    int NotificationsQueued = 0)
{
    public static readonly InsufficiencySweepResult Empty = new(0, 0, 0, 0);
}

