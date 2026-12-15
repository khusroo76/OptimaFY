namespace OptimaFY.OptimumCore.Application.Applicants;

internal sealed record GatewayFailureEnvelope(
    bool Success,
    GatewayFailureStatus? Status,
    GatewayValidationField[]? ValidationErrors);

internal sealed record GatewayFailureStatus(int Code, string? Description);

internal sealed record GatewayValidationField(string Field, string Message);

internal sealed record CaseEngineCase(
    Guid Id,
    string ReferenceNumber,
    string ApplicantId,
    string ApplicantName,
    string ApplicantEmail,
    string? SubjectName,
    string Stage,
    string Status,
    string PortalStatus,
    string? OwnerAgentId,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    string? InsufficiencyReason,
    string? CustomerId,
    string? PackageCode,
    decimal? QuoteTotal,
    string? PackageCurrency,
    IReadOnlyList<CaseEngineCheck>? Checks);

internal sealed record CaseEngineCheck(
    string CheckCode,
    string Family,
    string Stage,
    string Status,
    string Result,
    string? MlrGapReason,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);
