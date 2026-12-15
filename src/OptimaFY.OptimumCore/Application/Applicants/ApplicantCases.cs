using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The applicant's case view, insufficiency document upload, notification history and activity log. Case
/// state comes from CaseEngine through the internal gateway; payment and document data come from the
/// portal's own store.
/// </summary>
public sealed partial class ApplicantCaseService
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly IApplicantCaseGateway _cases;
    private readonly ApplicantPayments _payments;
    private readonly ApplicantCaseDocuments _documents;
    private readonly ApplicantNotifications _notifications;
    private readonly ApplicantActivities _activities;
    private readonly IApplicantNotificationGateway _notificationHistory;
    private readonly ISystemClock _clock;

    public ApplicantCaseService(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        IApplicantCaseGateway cases,
        ApplicantPayments payments,
        ApplicantCaseDocuments documents,
        ApplicantNotifications notifications,
        ApplicantActivities activities,
        IApplicantNotificationGateway notificationHistory,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _cases = cases;
        _payments = payments;
        _documents = documents;
        _notifications = notifications;
        _activities = activities;
        _notificationHistory = notificationHistory;
        _clock = clock;
    }

    public async Task<Result<ApplicantCaseViewResponse>> GetCaseAsync(
        Guid applicantId,
        string referenceNumber,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantCaseViewResponse>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<ApplicantCaseViewResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        var detail = await _cases.GetCaseAsync(applicantId, referenceNumber, cancellationToken);

        if (detail.IsFailure)
        {
            return Result<ApplicantCaseViewResponse>.Fail(detail.Error!);
        }

        var value = detail.Value;
        var documents = await _documents.ListAsync(applicantId, value.ReferenceNumber, cancellationToken);
        var payment = await _payments.FindForCaseAsync(applicantId, value.ReferenceNumber, cancellationToken);

        return Result<ApplicantCaseViewResponse>.Ok(new ApplicantCaseViewResponse(
            value.CaseId,
            value.ReferenceNumber,
            value.ApplicantId,
            value.ApplicantName,
            value.SubjectName,
            value.Stage,
            value.Status,
            value.PortalStatus,
            value.PackageCode,
            value.QuoteTotal,
            value.PackageCurrency,
            value.SubmittedAt,
            value.ActivatedAt,
            value.LastTransitionAt,
            value.ClosedAt,
            new ApplicantCaseInsufficiency(
                !string.IsNullOrWhiteSpace(value.InsufficiencyReason), value.InsufficiencyReason),
            payment is null ? null : ApplicantPayments.ToResponse(payment),
            documents,
            value.Checks.Select(check => new ApplicantCaseViewCheck(
                check.CheckCode,
                check.Family,
                check.Stage,
                check.Status,
                check.Result,
                check.MlrGapReason,
                check.StartedAt,
                check.CompletedAt)).ToArray()));
    }
}
