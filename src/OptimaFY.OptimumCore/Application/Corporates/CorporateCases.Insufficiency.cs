using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Corporates;

public sealed partial class CorporateCases
{
    /// <summary>
    /// Attaches a document to an open insufficiency of a corporate case on the applicant's behalf (roadmap
    /// item 19, slice 10). The rules mirror the applicant portal: the corporate must own the case (and the
    /// user must see it), the check must be one the case runs, the insufficiency must be open, and the
    /// applicant row must be the one this corporate's client owns. The upload, the activity, the audit row and
    /// the corporate confirmation email land together.
    /// </summary>
    public async Task<Result<ApplicantCaseDocumentResponse>> UploadInsufficiencyDocumentAsync(
        Guid proId,
        string referenceNumber,
        string checkCode,
        ApplicantCaseDocumentUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.CreateCase, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(gate.Error!);
        }

        var (user, corporate) = gate.Value;
        var detail = await GetScopedCaseAsync(user, corporate, referenceNumber, cancellationToken);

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

        var applicant = await ResolveApplicantAsync(detail.Value, corporate, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.ApplicantNotFound,
                "The applicant on this case has no account under the corporate's client.");
        }

        var upload = request with
        {
            ApplicationNumber = detail.Value.ReferenceNumber,
            CheckReference = $"INSUFF-{normalized}",
            CheckCode = normalized,
        };

        var uploaded = await _documents.UploadAsync(
            applicant.Id,
            upload,
            ApplicantCaseDocumentPurpose.Insufficiency,
            detail.Value.ReferenceNumber,
            cancellationToken);

        if (uploaded.IsFailure)
        {
            return uploaded;
        }

        _notifications.InsufficiencyDocumentUploaded(user, detail.Value.ReferenceNumber, normalized);

        _audit.Record(
            UserAuditActions.CorporateInsufficiencyDocumentUploaded,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Document '{uploaded.Value.FileName}' uploaded for check {normalized} of case {detail.Value.ReferenceNumber} by {user.FullName}.");

        await _db.SaveChangesAsync(cancellationToken);

        return uploaded;
    }

    /// <summary>
    /// One case of the corporate the user is allowed to see: a reference the corporate did not submit answers
    /// 404, never 403, and a user without <c>view_all_cases</c> may only reach a case they submitted themselves.
    /// </summary>
    private async Task<Result<ApplicantCaseDetail>> GetScopedCaseAsync(
        Pro user,
        Corporate corporate,
        string referenceNumber,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(referenceNumber))
        {
            return Result<ApplicantCaseDetail>.Fail(
                AppError.Validation("referenceNumber", "A case reference number is required."));
        }

        var detail = await _corporateCases.GetCaseAsync(
            corporate.Id, referenceNumber.Trim(), cancellationToken);

        if (detail.IsFailure)
        {
            return detail;
        }

        if (user.HasPermission(CorporatePermission.ViewAllCases))
        {
            return detail;
        }

        var rows = await _corporateCases.GetAsync(corporate.Id, cancellationToken);

        if (rows.IsFailure)
        {
            return Result<ApplicantCaseDetail>.Fail(rows.Error!);
        }

        var submittedByMe = rows.Value.Cases.Any(item =>
            string.Equals(item.ReferenceNumber, referenceNumber.Trim(), StringComparison.OrdinalIgnoreCase)
            && item.SubmittedByUserId == user.Id.ToString("D"));

        return submittedByMe
            ? detail
            : Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.NotFound, $"Case '{referenceNumber}' does not exist.");
    }

    /// <summary>
    /// Finds the applicant row CaseEngine holds the case under. The row must be active and addressed as this
    /// client's own applicant (<c>{CLIENTCODE}:{email}</c>), so a corporate never reaches another client's
    /// applicant even when CaseEngine hands back a case it should not have.
    /// </summary>
    private async Task<Applicant?> ResolveApplicantAsync(
        ApplicantCaseDetail detail,
        Corporate corporate,
        CancellationToken cancellationToken)
    {
        if (corporate.ClientId is not { } clientId || !Guid.TryParse(detail.ApplicantId, out var applicantId))
        {
            return null;
        }

        var applicant = await _db.Applicants.FirstOrDefaultAsync(
            row => row.Id == applicantId && row.IsActive, cancellationToken);

        if (applicant is null)
        {
            return null;
        }

        var clientCode = await _db.Clients.AsNoTracking()
            .Where(client => client.Id == clientId)
            .Select(client => client.ClientCode)
            .FirstOrDefaultAsync(cancellationToken);

        return clientCode is not null
               && string.Equals(
                   applicant.ExternalId,
                   Applicant.ComposeExternalId(clientCode, detail.ApplicantEmail),
                   StringComparison.Ordinal)
            ? applicant
            : null;
    }
}
