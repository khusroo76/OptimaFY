using System.Text.Json;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Upload body for one check document. <c>ApplicationNumber</c> is the draft number (or the case
/// reference when adding an insufficiency document); <c>CheckReference</c> is the per-check reference the
/// draft assigned; <c>CheckCode</c> names the check the document evidences.
/// </summary>
public sealed record ApplicantCaseDocumentUploadRequest(
    string? ApplicationNumber = null,
    string? CheckReference = null,
    string? CheckCode = null,
    string? FileName = null,
    string? ContentType = null,
    string? ContentBase64 = null);

public sealed record ApplicantCaseDocumentResponse(
    Guid DocumentId,
    string ApplicationNumber,
    string CheckReference,
    string CheckCode,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset UploadedAt,
    string Purpose,
    string? CaseReference,
    string? DetectedDocumentType,
    string? ExpectedDocumentType,
    bool DocumentTypeFlagged,
    bool OcrSucceeded,
    string? OcrError,
    IReadOnlyDictionary<string, JsonElement>? ExtractedFields,
    IReadOnlyList<string>? OcrFlags)
{
    public static ApplicantCaseDocumentResponse From(ApplicantCaseDocument document)
    {
        var ocr = ParseOcr(document.OcrJson);

        return new ApplicantCaseDocumentResponse(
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
            ocr?.Succeeded ?? false,
            ocr?.Error,
            ocr?.Fields,
            ocr?.Flags);
    }

    internal static DocumentOcrResult? ParseOcr(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<DocumentOcrResult>(json, EventSerializer.Options);
}

/// <summary>One stored document including the bytes as base64, for the applicant that owns it only.</summary>
public sealed record ApplicantCaseDocumentContentResponse(
    ApplicantCaseDocumentResponse Document,
    string ContentBase64);
