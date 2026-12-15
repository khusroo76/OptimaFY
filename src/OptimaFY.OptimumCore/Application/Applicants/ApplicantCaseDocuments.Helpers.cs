using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseDocuments
{
    private static Dictionary<string, string[]> ValidateUpload(ApplicantCaseDocumentUploadRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ApplicationNumber))
        {
            errors["applicationNumber"] = ["An application or case number is required."];
        }

        if (string.IsNullOrWhiteSpace(request.CheckReference))
        {
            errors["checkReference"] = ["The check reference is required."];
        }

        if (string.IsNullOrWhiteSpace(request.CheckCode))
        {
            errors["checkCode"] = ["A check code is required."];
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

        return errors;
    }

    private static byte[] Decode(string contentBase64, out AppError? error)
    {
        error = null;

        try
        {
            var bytes = Convert.FromBase64String(StripDataUri(contentBase64));

            if (bytes.Length == 0)
            {
                error = AppError.Validation("contentBase64", "The document payload is empty.");
            }

            return bytes;
        }
        catch (FormatException)
        {
            error = AppError.Validation("contentBase64", "The payload is not valid base64.");

            return [];
        }
    }

    private static string StripDataUri(string value)
    {
        var comma = value.IndexOf(',', StringComparison.Ordinal);

        return value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0
            ? value[(comma + 1)..]
            : value.Trim();
    }

    private async Task<bool> HasReachedLimitAsync(
        Guid applicantId,
        string applicationNumber,
        CancellationToken cancellationToken) =>
        await _db.ApplicantCaseDocuments.CountAsync(
            document => document.ApplicantId == applicantId
                        && document.ApplicationNumber == applicationNumber,
            cancellationToken) >= MaxDocumentsPerApplication;

    private async Task<DocumentOcrResult> RunOcrAsync(
        DocumentOcrRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _ocr.ExtractAsync(request, cancellationToken)
                   ?? DocumentOcrResult.Failed("The OCR provider returned an empty answer.");
        }
        catch (Exception exception)
        {
            return DocumentOcrResult.Failed("The OCR provider failed: " + exception.Message);
        }
    }
}
