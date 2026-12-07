using OptimaFY.CaseEngine.Cases;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.CaseEngine.Contracts;

public sealed record SubmitCaseRequest(
    string ApplicantId,
    string ApplicantName,
    string ApplicantEmail,
    string? SubjectName = null,
    string? CustomerId = null,
    string? ApplicantPhone = null);

public sealed record AssignCaseRequest(string AgentId);

/// <summary>Optional reason; mandatory for transitions that the state machine flags.</summary>
public sealed record TransitionRequest(string? Reason = null);

public sealed record SpokeCheckResponse(
    SpokeType Spoke,
    SpokeStage Stage,
    SpokeStatusId Status,
    CheckResult Result,
    string? MlrGapReason,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record CaseResponse(
    Guid Id,
    string ReferenceNumber,
    string ApplicantId,
    string ApplicantName,
    string ApplicantEmail,
    string? SubjectName,
    CaseStage Stage,
    CaseStatusId Status,
    PortalStatus PortalStatus,
    ValidationOutcome Outcome,
    CaseReportOutcome ReportOutcome,
    string? OwnerAgentId,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? ChecksStartedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    string? InsufficiencyReason,
    string? CustomerId,
    IReadOnlyList<SpokeCheckResponse> SpokeChecks,
    string? ApplicantPhone = null)
{
    public static CaseResponse From(CaseFile file) => new(
        file.Id,
        file.ReferenceNumber,
        file.ApplicantId,
        file.ApplicantName,
        file.ApplicantEmail,
        file.SubjectName,
        file.Stage,
        file.Status,
        file.PortalStatus,
        file.Outcome,
        file.ReportOutcome,
        file.OwnerAgentId,
        file.SubmittedAt,
        file.ActivatedAt,
        file.ChecksStartedAt,
        file.LastTransitionAt,
        file.ClosedAt,
        file.InsufficiencyReason,
        file.CustomerId,
        file.SpokeChecks
            .OrderBy(check => check.Type)
            .Select(check => new SpokeCheckResponse(
                check.Type, check.Stage, check.Status, check.Result,
                check.MlrGapReason, check.StartedAt, check.CompletedAt))
            .ToArray(),
        file.ApplicantPhone);
}

/// <summary>Row of the agent worklist ("My cases") and of the applicant's case history.</summary>
public sealed record CaseListItem(
    Guid Id,
    string ReferenceNumber,
    string ApplicantName,
    CaseStage Stage,
    CaseStatusId Status,
    PortalStatus PortalStatus,
    string? OwnerAgentId,
    DateTimeOffset SubmittedAt,
    DateTimeOffset LastTransitionAt)
{
    public static CaseListItem From(CaseFile file) => new(
        file.Id, file.ReferenceNumber, file.ApplicantName, file.Stage, file.Status,
        file.PortalStatus, file.OwnerAgentId, file.SubmittedAt, file.LastTransitionAt);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record CaseQuery(
    CaseStage? Stage = null,
    string? OwnerAgentId = null,
    string? ApplicantId = null,
    bool? Open = null,
    int Page = 1,
    int PageSize = 25,
    IReadOnlyCollection<string>? ClientCodes = null);
