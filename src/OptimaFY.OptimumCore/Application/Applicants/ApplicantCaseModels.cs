namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed record ApplicantCaseViewCheck(
    string CheckCode,
    string Family,
    string Stage,
    string Status,
    string Result,
    string? MlrGapReason,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record ApplicantCaseInsufficiency(bool IsOpen, string? Reason);

/// <summary>The applicant's view of one case: status, checks, payment summary and the documents they uploaded.</summary>
public sealed record ApplicantCaseViewResponse(
    Guid CaseId,
    string ReferenceNumber,
    string ApplicantId,
    string ApplicantName,
    string? SubjectName,
    string Stage,
    string Status,
    string PortalStatus,
    string? PackageCode,
    decimal? QuoteTotal,
    string? Currency,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    ApplicantCaseInsufficiency Insufficiency,
    ApplicantPaymentResponse? Payment,
    IReadOnlyList<ApplicantCaseDocumentResponse> Documents,
    IReadOnlyList<ApplicantCaseViewCheck> Checks);

public sealed record ApplicantNotificationResponse(
    Guid Id,
    Guid? CaseId,
    string Recipient,
    string Channel,
    string TemplateKey,
    string? Subject,
    string Body,
    string Status,
    string DeliveryStatus,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    string? LastError)
{
    public static ApplicantNotificationResponse From(ApplicantNotificationRecord record) => new(
        record.Id,
        record.CaseId,
        record.Recipient,
        record.Channel,
        record.TemplateKey,
        record.Subject,
        record.Body,
        record.Status,
        record.DeliveryStatus,
        record.Attempts,
        record.CreatedAt,
        record.SentAt,
        record.LastError);
}
