using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseService
{
    /// <summary>The applicant's notification history, with the delivery state mapped for the portal.</summary>
    public async Task<Result<IReadOnlyList<ApplicantNotificationResponse>>> ListNotificationsAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<IReadOnlyList<ApplicantNotificationResponse>>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<IReadOnlyList<ApplicantNotificationResponse>>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        var records = await _notificationHistory.ListForRecipientAsync(applicant.Email, cancellationToken);

        return records.IsFailure
            ? Result<IReadOnlyList<ApplicantNotificationResponse>>.Fail(records.Error!)
            : Result<IReadOnlyList<ApplicantNotificationResponse>>.Ok(
                records.Value.Select(ApplicantNotificationResponse.From).ToArray());
    }

    /// <summary>The applicant's ALCOA+ activity log page with its hash-chain verification result.</summary>
    public async Task<Result<ApplicantActivityPage>> GetActivityAsync(
        Guid applicantId,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantActivityPage>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<ApplicantActivityPage>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        return Result<ApplicantActivityPage>.Ok(
            await _activities.ListAsync(applicantId, page, pageSize, cancellationToken));
    }
}
