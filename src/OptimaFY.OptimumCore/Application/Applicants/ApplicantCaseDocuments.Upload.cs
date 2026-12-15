using System.Security.Cryptography;
using System.Text.Json;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseDocuments
{
    public async Task<Result<ApplicantCaseDocumentResponse>> UploadAsync(
        Guid applicantId,
        ApplicantCaseDocumentUploadRequest request,
        ApplicantCaseDocumentPurpose purpose,
        string? caseReference,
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

        var errors = ValidateUpload(request);

        if (errors.Count > 0)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(AppError.Validation(errors));
        }

        var contentType = (request.ContentType ?? string.Empty).Trim().ToLowerInvariant();

        if (!AllowedContentTypes.Contains(contentType, StringComparer.Ordinal))
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.DocumentTypeNotAllowed, "A document must be PDF, JPEG or PNG.");
        }

        var decoded = Decode(request.ContentBase64!, out var decodeError);

        if (decodeError is not null)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(decodeError);
        }

        if (decoded.LongLength > MaxDocumentBytes)
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.DocumentTooLarge,
                $"A document may be at most {MaxDocumentBytes / (1024 * 1024)} MB.");
        }

        var applicationNumber = request.ApplicationNumber!.Trim();
        var checkCode = request.CheckCode!.Trim().ToUpperInvariant();

        if (await HasReachedLimitAsync(applicant.Id, applicationNumber, cancellationToken))
        {
            return Result<ApplicantCaseDocumentResponse>.Fail(
                ErrorCodes.DocumentLimitExceeded,
                $"An application may carry at most {MaxDocumentsPerApplication} documents.");
        }

        var definition = await _packages.FindDefinitionAsync(applicantId, checkCode, cancellationToken);
        var expectedTypes = CheckOcrHints.ExpectedDocumentTypes(definition?.DefinitionJson);
        var expectedType = expectedTypes.FirstOrDefault();

        var document = ApplicantCaseDocument.Store(
            applicant.Id,
            applicationNumber,
            request.CheckReference!,
            checkCode,
            request.FileName!,
            contentType,
            decoded,
            Convert.ToHexString(SHA256.HashData(decoded)).ToLowerInvariant(),
            _clock.UtcNow,
            purpose,
            caseReference);

        var ocr = await RunOcrAsync(new DocumentOcrRequest(
            document.Id, document.FileName, contentType, checkCode, decoded), cancellationToken);

        var detected = string.IsNullOrWhiteSpace(ocr.DocumentType)
            ? null
            : ocr.DocumentType.Trim().ToUpperInvariant();

        var flagged = detected is not null
                      && expectedType is not null
                      && !expectedTypes.Contains(detected, StringComparer.OrdinalIgnoreCase);

        document.ApplyOcr(detected, expectedType, flagged, JsonSerializer.Serialize(ocr, EventSerializer.Options));

        _db.ApplicantCaseDocuments.Add(document);

        await _activities.AppendAsync(
            applicant.Id,
            ApplicantActivityActions.DocumentUploaded,
            nameof(ApplicantCaseDocument),
            document.Id.ToString("D"),
            applicationNumber,
            caseReference,
            $"Uploaded '{document.FileName}' for check {checkCode} ({document.SizeBytes} bytes).",
            cancellationToken: cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantCaseDocumentResponse>.Ok(ApplicantCaseDocumentResponse.From(document));
    }
}
