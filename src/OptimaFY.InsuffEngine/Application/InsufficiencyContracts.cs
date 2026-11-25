using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.InsuffEngine.Domain;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>Mirror of the CaseEngine event we consume (same JSON shape, no shared assembly).</summary>
public sealed record CaseInsufficiencyMarkedEvent(
    Guid CaseId, string Reason, string? OwnerAgentId, DateTimeOffset RaisedAt);

/// <summary>Published on fy.insuff.events whenever an insufficiency changes.</summary>
public sealed record InsufficiencyEventPayload(
    Guid CaseId,
    Guid InsufficiencyId,
    InsufficiencyType Type,
    InsufficiencyStatusId Status,
    string SlaBand,
    int AttemptCount,
    DateTimeOffset? NextAttemptDueAt,
    DateTimeOffset WindowEndsAt,
    string? Reason);

public sealed record InsufficiencyAttemptPayload(
    Guid CaseId,
    Guid InsufficiencyId,
    int AttemptNumber,
    AttemptChannel Channel,
    AttemptOutcome Outcome,
    string PerformedBy,
    DateTimeOffset PerformedAt,
    int AttemptsRemaining);

public sealed record InsufficiencyAttemptResponse(
    int AttemptNumber,
    AttemptChannel Channel,
    AttemptStatus Status,
    AttemptOutcome? Outcome,
    DateTimeOffset? ScheduledFor,
    DateTimeOffset? PerformedAt,
    string? PerformedBy,
    string? Notes);

public sealed record InsufficiencyResponse(
    Guid Id,
    Guid CaseId,
    string ReferenceNumber,
    InsufficiencyType Type,
    string Reason,
    InsufficiencyStatusId Status,
    string SlaBand,
    DateTimeOffset RaisedAt,
    DateTimeOffset WindowEndsAt,
    DateTimeOffset? ResolvedAt,
    int AttemptCount,
    DateTimeOffset? NextAttemptDueAt,
    bool IsOpen,
    IReadOnlyList<InsufficiencyAttemptResponse> Attempts)
{
    public static InsufficiencyResponse From(Insufficiency insufficiency) => new(
        insufficiency.Id,
        insufficiency.CaseId,
        insufficiency.ReferenceNumber,
        insufficiency.Type,
        insufficiency.Reason,
        insufficiency.Status,
        insufficiency.SlaBand,
        insufficiency.RaisedAt,
        insufficiency.WindowEndsAt,
        insufficiency.ResolvedAt,
        insufficiency.AttemptCount,
        insufficiency.NextAttemptDueAt,
        insufficiency.IsOpen,
        insufficiency.Attempts
            .OrderBy(attempt => attempt.AttemptNumber)
            .Select(attempt => new InsufficiencyAttemptResponse(
                attempt.AttemptNumber,
                attempt.Channel,
                attempt.Status,
                attempt.Outcome,
                attempt.ScheduledFor,
                attempt.PerformedAt,
                attempt.PerformedBy,
                attempt.Notes))
            .ToArray());
}
