using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.CaseEngine.Cases;

// Payloads published on fy.case.events / fy.spoke.commands.
// Records only: the envelope carries the metadata, so no envelope fields are repeated here.
public sealed record CaseSubmittedPayload(
    Guid CaseId, string ReferenceNumber, string ApplicantId, string ApplicantName, DateTimeOffset SubmittedAt);

public sealed record CaseActivatedPayload(
    Guid CaseId,
    string? OwnerAgentId,
    DateTimeOffset ActivatedAt,
    string? CustomerId = null);

public sealed record CaseAssignedPayload(
    Guid CaseId, string? PreviousAgentId, string AgentId, DateTimeOffset AssignedAt);

public sealed record CaseStatusChangedPayload(
    Guid CaseId, CaseStage From, CaseStage To, CaseStatusId Status, PortalStatus PortalStatus, DateTimeOffset ChangedAt);

/// <summary>One check as it appears in a case event: its identity and the family it reports under.</summary>
public sealed record CaseCheckStarted(string CheckCode, string Family);

public sealed record CaseChecksStartedPayload(
    Guid CaseId, IReadOnlyList<CaseCheckStarted> Checks, DateTimeOffset StartedAt);

/// <summary>
/// A check moved. Published as <c>case.spoke-updated</c> (wire name frozen): the payload carries the check
/// code as the identity and the family for grouping, never a position in a fixed list of three.
/// </summary>
public sealed record CaseCheckUpdatedPayload(
    Guid CaseId,
    string CheckCode,
    string Family,
    SpokeStage Stage,
    SpokeStatusId Status,
    CheckResult Result,
    DateTimeOffset UpdatedAt);

public sealed record CaseAggregationPayload(
    Guid CaseId, CaseReportOutcome Outcome, DateTimeOffset CompletedAt);

public sealed record CaseInsufficiencyPayload(
    Guid CaseId,
    string Reason,
    string? OwnerAgentId,
    DateTimeOffset RaisedAt,
    string? CustomerId = null,
    string? ApplicantEmail = null,
    string? ApplicantPhone = null,
    string? ApplicantName = null,
    string? Locale = null);

public sealed record CaseCorrectionsPayload(Guid CaseId, string? Reason, DateTimeOffset At);

public sealed record CaseMarkedSufficientPayload(
    Guid CaseId, CaseReportOutcome Outcome, DateTimeOffset At);

public sealed record CaseClosedPayload(Guid CaseId, CaseStage Stage, DateTimeOffset ClosedAt);

/// <summary>Mirror of a case closed because its client was deactivated.</summary>
public sealed record CaseCancelledPayload(Guid CaseId, string Reason, DateTimeOffset CancelledAt);

/// <summary>
/// Command consumed by SpokeEngine: run one check for a case. The check code is the identity and the
/// family rides along for reporting, so the runner never has to know a fixed list of check types.
/// </summary>
public sealed record SpokeStartRequestedPayload(
    Guid CaseId, string ReferenceNumber, string CheckCode, string Family, DateTimeOffset RequestedAt);
