using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Identity documents the applicant uploads to OptimumCore itself. The same three content types and the same
/// per-document cap CaseEngine's intake enforces apply, so a file accepted here is one the intake would take;
/// the bytes stay here (CaseEngine is metadata-only by design) and the SHA-256 is what ties the two together.
/// </summary>
public sealed class ApplicantDocuments
{
    private static readonly string[] AllowedContentTypes = ["application/pdf", "image/jpeg", "image/png"];

    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly ApplicantDirectory _directory;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public ApplicantDocuments(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        ApplicantDirectory directory,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _directory = directory;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<ApplicantDocumentResponse>> UploadAsync(
        Guid applicantId,
        ApplicantDocumentUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantDocumentResponse>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<ApplicantDocumentResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        var errors = new Dictionary<string, string[]>();
        var contentType = (request.ContentType ?? string.Empty).Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(request.DocumentType))
        {
            errors["documentType"] = ["An identity-document type is required."];
        }

        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            errors["fileName"] = ["A file name is required."];
        }
        else if (request.FileName.Trim().Length > 200)
        {
            errors["fileName"] = ["A file name cannot be longer than 200 characters."];
        }

        if (string.IsNullOrWhiteSpace(request.ContentBase64))
        {
            errors["contentBase64"] = ["The document content (base64) is required."];
        }

        if (errors.Count > 0)
        {
            return Result<ApplicantDocumentResponse>.Fail(AppError.Validation(errors));
        }

        if (!AllowedContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
        {
            return Result<ApplicantDocumentResponse>.Fail(
                ErrorCodes.DocumentTypeNotAllowed, "A document must be PDF, JPEG or PNG.");
        }

        var documentType = request.DocumentType!.Trim().ToUpperInvariant();

        if (!await _directory.IsIdentityDocumentTypeAsync(documentType, cancellationToken))
        {
            return Result<ApplicantDocumentResponse>.Fail(ErrorCodes.IdentityDocumentTypeNotAllowed,
                $"'{documentType}' is not an identity-document type this platform accepts.");
        }

        byte[] content;

        try
        {
            content = Convert.FromBase64String(StripDataUri(request.ContentBase64!));
        }
        catch (FormatException)
        {
            return Result<ApplicantDocumentResponse>.Fail(
                AppError.Validation("contentBase64", "The payload is not valid base64."));
        }

        if (content.Length == 0)
        {
            return Result<ApplicantDocumentResponse>.Fail(
                AppError.Validation("contentBase64", "The document payload is empty."));
        }

        if (content.LongLength > ApplicantDocument.MaxBytes)
        {
            return Result<ApplicantDocumentResponse>.Fail(ErrorCodes.DocumentTooLarge,
                $"A document may be at most {ApplicantDocument.MaxBytes / (1024 * 1024)} MB.");
        }

        var document = ApplicantDocument.Store(
            applicant.Id,
            documentType,
            request.FileName!,
            contentType,
            content,
            Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
            _clock.UtcNow);

        _db.ApplicantDocuments.Add(document);

        _audit.RecordFor(
            applicant.Id,
            applicant.FullName,
            UserAuditActions.ApplicantDocumentUploaded,
            AuditEntityTypes.Applicant,
            applicant.Id,
            $"Applicant uploaded {document.DocumentType} '{document.FileName}' ({document.SizeBytes} bytes).");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantDocumentResponse>.Ok(ApplicantDocumentResponse.From(document));
    }

    /// <summary>Metadata only: a list never drags the document bytes out of the database.</summary>
    public async Task<IReadOnlyList<ApplicantDocumentResponse>> ListAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default) =>
        await _db.ApplicantDocuments
            .AsNoTracking()
            .Where(document => document.ApplicantId == applicantId)
            .OrderByDescending(document => document.UploadedAt)
            .Select(document => new ApplicantDocumentResponse(
                document.Id,
                document.DocumentType,
                document.FileName,
                document.ContentType,
                document.SizeBytes,
                document.Sha256,
                document.UploadedAt))
            .ToArrayAsync(cancellationToken);

    private static string StripDataUri(string value)
    {
        var comma = value.IndexOf(',', StringComparison.Ordinal);

        return value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0
            ? value[(comma + 1)..]
            : value.Trim();
    }
}
