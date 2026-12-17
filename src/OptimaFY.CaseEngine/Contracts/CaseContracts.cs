using System.Text.Json;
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
    string? ApplicantPhone = null,
    Guid? SubmittedByCorporateId = null,
    string? SubmittedByUserId = null,
    string? SubmittedByUserName = null);

public sealed record AssignCaseRequest(string AgentId);

/// <summary>Optional reason; mandatory for transitions that the state machine flags.</summary>
public sealed record TransitionRequest(string? Reason = null);

/// <summary>
/// One document attached to a check. <c>ContentBase64</c> is the file itself (D3): the applicant portal has
/// no object store in the flow yet, and a size limit is cheaper to enforce at the edge than a second hop.
/// <c>Values</c> are the field values the applicant typed for that check, validated against the check's
/// frozen schema.
/// </summary>
public sealed record IntakeDocument(
    string CheckCode,
    string FileName,
    string ContentType,
    string ContentBase64,
    Dictionary<string, JsonElement>? Values = null);

/// <summary>
/// An applicant's intake: who they are, which client and package the case is for, which optional checks they
/// selected or asked for in their own words, and the documents that evidence each check.
/// </summary>
public sealed record IntakeCaseRequest(
    string ApplicantId,
    string ApplicantName,
    string ApplicantEmail,
    string ClientCode,
    string? SubjectName = null,
    string? ApplicantPhone = null,
    string? PackageCode = null,
    IReadOnlyList<string>? RequestedChecks = null,
    IReadOnlyList<string>? SelectedOptionalChecks = null,
    string? FreeText = null,
    string? Locale = null,
    IReadOnlyList<IntakeDocument>? Documents = null,
    Guid? SubmittedByCorporateId = null,
    string? SubmittedByUserId = null,
    string? SubmittedByUserName = null);

/// <summary>
/// One check of a case. <c>CheckCode</c> is the identity of the check; <c>Family</c> is the reporting bucket
/// (Education, Employment, …) and is free text, so a client may run checks of any family.
/// </summary>
public sealed record CaseCheckResponse(
    string CheckCode,
    string Family,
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
    IReadOnlyList<CaseCheckResponse> Checks,
    string? ApplicantPhone = null,
    string? ConfigurationDefinitionId = null,
    int? ConfigurationVersion = null,
    string? ConfigurationFingerprint = null,
    DateTimeOffset? ConfigurationPinnedAt = null,
    IReadOnlyList<string>? ConfigurationCheckCodes = null,
    string? CancelledReason = null,
    string? PackageCode = null,
    int? PackageVersion = null,
    decimal? PackagePrice = null,
    string? PackageCurrency = null,
    decimal? QuoteTotal = null,
    Guid? SubmittedByCorporateId = null,
    string? SubmittedByUserId = null,
    string? SubmittedByUserName = null)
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
        file.Checks
            .OrderBy(check => check.Family, StringComparer.OrdinalIgnoreCase)
            .ThenBy(check => check.CheckCode, StringComparer.OrdinalIgnoreCase)
            .Select(check => new CaseCheckResponse(
                check.CheckCode, check.Family, check.Stage, check.Status, check.Result,
                check.MlrGapReason, check.StartedAt, check.CompletedAt))
            .ToArray(),
        file.ApplicantPhone,
        file.ConfigurationDefinitionId,
        file.ConfigurationVersion,
        file.ConfigurationFingerprint,
        file.ConfigurationPinnedAt,
        file.Configuration?.CheckCodes,
        file.CancelledReason,
        file.Configuration?.Package?.PackageCode,
        file.Configuration?.Package?.Version,
        file.Configuration?.Package?.Price,
        file.Configuration?.Package?.Currency,
        file.Configuration is null || file.Configuration.Package is null
            ? null
            : file.Configuration.QuoteTotal,
        file.SubmittedByCorporateId,
        file.SubmittedByUserId,
        file.SubmittedByUserName);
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
    DateTimeOffset LastTransitionAt,
    Guid? SubmittedByCorporateId = null,
    string? SubmittedByUserName = null)
{
    public static CaseListItem From(CaseFile file) => new(
        file.Id, file.ReferenceNumber, file.ApplicantName, file.Stage, file.Status,
        file.PortalStatus, file.OwnerAgentId, file.SubmittedAt, file.LastTransitionAt,
        file.SubmittedByCorporateId, file.SubmittedByUserName);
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
    IReadOnlyCollection<string>? ClientCodes = null,
    Guid? CorporateId = null);

/// <summary>
/// One in-flight case, as OptimumCore sees it when it has to decide whether a definition may be
/// retired or a client may lose its key account manager.
/// </summary>
public sealed record InFlightCase(
    Guid CaseId,
    string ReferenceNumber,
    string? ClientCode,
    CaseStage Stage,
    string? DefinitionId,
    int? DefinitionVersion,
    IReadOnlyList<string> CheckCodes,
    bool IsPinned);

/// <summary>Filters on the in-flight surface. Every member is optional; no filter means "all".</summary>
public sealed record InFlightCaseQuery(
    string? ClientCode = null,
    string? DefinitionId = null,
    string? CheckCode = null);

public sealed record InFlightCaseSummary(IReadOnlyList<InFlightCase> Cases)
{
    public int Count => Cases.Count;
}

/// <summary>
/// The client's two case counters as OptimumCore's client screen shows them: every case the client has and
/// the ones still in flight. One row per client, so the counters never pull the case list to count it.
/// </summary>
public sealed record ClientCaseCount(int Total, int InFlight);

/// <summary>Outcome of cancelling every in-flight case of one client.</summary>
public sealed record ClientDeactivationResult(string ClientCode, int Cancelled, IReadOnlyList<Guid> CaseIds);

/// <summary>Optional body of the deactivation route: the reason recorded on every cancelled case.</summary>
public sealed record DeactivateClientCasesRequest(string? Reason = null);

/// <summary>
/// One case of an applicant as the applicant portal lists it: the current stage and status (G14 - there is no
/// durable per-case history yet), the package it was pinned to, and the timestamps the dashboard prints.
/// </summary>
public sealed record ApplicantCaseItem(
    Guid CaseId,
    string ReferenceNumber,
    string? ClientCode,
    CaseStage Stage,
    CaseStatusId Status,
    PortalStatus PortalStatus,
    string? PackageCode,
    DateTimeOffset SubmittedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    Guid? SubmittedByCorporateId = null,
    string? SubmittedByUserId = null,
    string? SubmittedByUserName = null,
    string? ApplicantName = null);

/// <summary>
/// Every case of one applicant, newest first. OptimumCore reads it for the dashboard and for the profile lock
/// (any case that has not reached a terminal stage locks the profile).
/// </summary>
public sealed record ApplicantCasesResult(string ApplicantId, IReadOnlyList<ApplicantCaseItem> Cases)
{
    public int Count => Cases.Count;
}

/// <summary>
/// Every case a corporate submitted through the portal, newest first (roadmap item 19, slice 5). The
/// corporate dashboard, the IMS Applications tab and the corporate ownership check of one reference all
/// read this one internal answer.
/// </summary>
public sealed record CorporateCasesResult(Guid CorporateId, IReadOnlyList<ApplicantCaseItem> Cases)
{
    public int Count => Cases.Count;
}
