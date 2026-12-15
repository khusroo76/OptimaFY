using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseService
{
    /// <summary>
    /// Attaches an additional document to a check of a case with an open insufficiency. The case must
    /// belong to the applicant, the check must be one the case runs, and the insufficiency must be open.
    /// </summary>
    public async Task<Result<ApplicantCaseDocumentResponse>> UploadInsufficiencyDocumentAsync(
        Guid applicantId,
        string referenceNumber,
        string checkCode,
        ApplicantCaseDocumentUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        var detail = await _cases.GetCaseAsync(applicantId, referenceNumber, cancellationToken);

        if (detail.IsFailure)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(detail.Error!);
        }

        if (string.IsNullOrWhiteSpace(detail.Value.InsufficiencyReason))
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.InsufficiencyNotFound, "This case has no open insufficiency.");
        }

        var normalized = (checkCode ?? string.Empty).Trim().ToUpperInvariant();

        if (!detail.Value.Checks.Any(check =>
                string.Equals(check.CheckCode, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.IntakeCheckUnresolved, $"Check '{normalized}' is not part of this case.");
        }

        var upload = request with
        {
            ApplicationNumber = detail.Value.ReferenceNumber,
            CheckReference = $"INSUFF-{normalized}",
            CheckCode = normalized,
        };

        var uploaded = await _documents.UploadAsync(
            applicantId,
            upload,
            ApplicantCaseDocumentPurpose.Insufficiency,
            detail.Value.ReferenceNumber,
            cancellationToken);

        if (uploaded.IsFailure)
        {
            return uploaded;
        }

        _notifications.InsufficiencyDocumentUploaded(applicant, detail.Value.ReferenceNumber, normalized);

        await _db.SaveChangesAsync(cancellationToken);

        return uploaded;
    }
}
