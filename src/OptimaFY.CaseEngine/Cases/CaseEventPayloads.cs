using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.CaseEngine.Cases;

// Payloads published on fy.case.events / fy.spoke.commands / fy.integration.commands.
// Records only: the envelope carries the metadata, so no envelope fields are repeated here.
public sealed record CaseSubmittedPayload(
    Guid CaseId, string ReferenceNumber, string ApplicantId, string ApplicantName, DateTimeOffset SubmittedAt);

public sealed record CaseActivatedPayload(Guid CaseId, string? OwnerAgentId, DateTimeOffset ActivatedAt);

public sealed record CaseAssignedPayload(
    Guid CaseId, string? PreviousAgentId, string AgentId, DateTimeOffset AssignedAt);

public sealed record CaseStatusChangedPayload(
    Guid CaseId, CaseStage From, CaseStage To, CaseStatusId Status, PortalStatus PortalStatus, DateTimeOffset ChangedAt);

public sealed record CaseChecksStartedPayload(Guid CaseId, IReadOnlyList<SpokeType> Spokes, DateTimeOffset StartedAt);

public sealed record CaseSpokeUpdatedPayload(
    Guid CaseId, SpokeType Spoke, SpokeStage Stage, SpokeStatusId Status, CheckResult Result, DateTimeOffset UpdatedAt);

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

/// <summary>Command consumed by SpokeEngine: run one check for a case.</summary>
public sealed record SpokeStartRequestedPayload(
    Guid CaseId, string ReferenceNumber, SpokeType Spoke, DateTimeOffset RequestedAt);

/// <summary>Command consumed by IntegrationEngine: hand the composed report over to CSG.</summary>
public sealed record CsgHandoverRequestedPayload(
    Guid CaseId, string ReferenceNumber, CaseReportOutcome Outcome, DateTimeOffset RequestedAt);
