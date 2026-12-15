using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseDocuments
{
    /// <summary>Metadata list; the bytes never travel in a list and extracted fields come from a fetch.</summary>
    public async Task<IReadOnlyList<ApplicantCaseDocumentResponse>> ListAsync(
        Guid applicantId,
        string? applicationNumber = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.ApplicantCaseDocuments
            .AsNoTracking()
            .Where(document => document.ApplicantId == applicantId);

        if (!string.IsNullOrWhiteSpace(applicationNumber))
        {
            var number = applicationNumber.Trim();

            query = query.Where(document =>
                document.ApplicationNumber == number || document.CaseReference == number);
        }

        return await query
            .OrderByDescending(document => document.UploadedAt)
            .Select(document => new ApplicantCaseDocumentResponse(
                document.Id,
                document.ApplicationNumber,
                document.CheckReference,
                document.CheckCode,
                document.FileName,
                document.ContentType,
                document.SizeBytes,
                document.Sha256,
                document.UploadedAt,
                document.Purpose.ToString(),
                document.CaseReference,
                document.DetectedDocumentType,
                document.ExpectedDocumentType,
                document.DocumentTypeFlagged,
                document.OcrJson != null,
                null,
                null,
                null))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>Fetches one owned document with its bytes as base64; another applicant's id is not found.</summary>
    public async Task<Result<ApplicantCaseDocumentContentResponse>> GetContentAsync(
        Guid applicantId,
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        var document = await _db.ApplicantCaseDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.Id == documentId && row.ApplicantId == applicantId,
                cancellationToken);

        return document is null
            ? Result<ApplicantCaseDocumentContentResponse>.Fail(
                ErrorCodes.IdentityDocumentNotFound, "No document exists with that id.")
            : Result<ApplicantCaseDocumentContentResponse>.Ok(new ApplicantCaseDocumentContentResponse(
                ApplicantCaseDocumentResponse.From(document),
                Convert.ToBase64String(document.Content)));
    }

    /// <summary>Used by validation and submission: the owned bytes for the given document ids of a draft.</summary>
    public async Task<IReadOnlyList<ApplicantCaseDocument>> LoadAsync(
        Guid applicantId,
        string applicationNumber,
        IReadOnlyCollection<Guid> documentIds,
        CancellationToken cancellationToken = default)
    {
        if (documentIds.Count == 0)
        {
            return [];
        }

        return await _db.ApplicantCaseDocuments
            .AsNoTracking()
            .Where(document => document.ApplicantId == applicantId
                               && document.ApplicationNumber == applicationNumber
                               && documentIds.Contains(document.Id))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>Re-labels the stored documents when the application becomes a case.</summary>
    public async Task AttachToCaseAsync(
        Guid applicantId,
        string draftNumber,
        string caseReference,
        CancellationToken cancellationToken = default)
    {
        var documents = await _db.ApplicantCaseDocuments
            .Where(document => document.ApplicantId == applicantId
                               && document.ApplicationNumber == draftNumber)
            .ToArrayAsync(cancellationToken);

        foreach (var document in documents)
        {
            document.AttachToCase(caseReference);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
