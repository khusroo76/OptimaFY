using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantDrafts
{
    private static byte[]? DecodeSignatureImage(string? base64, string? contentType, out AppError? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        var normalized = (contentType ?? "image/jpeg").Trim().ToLowerInvariant();

        if (normalized is not ("image/jpeg" or "image/jpg"))
        {
            error = AppError.Validation("signatureImageContentType", "A signature image must be JPEG.");
            return null;
        }

        byte[] bytes;

        try
        {
            var comma = base64.IndexOf(',', StringComparison.Ordinal);
            var payload = base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0
                ? base64[(comma + 1)..]
                : base64.Trim();

            bytes = Convert.FromBase64String(payload);
        }
        catch (FormatException)
        {
            error = AppError.Validation("signatureImageBase64", "The signature image is not valid base64.");
            return null;
        }

        if (bytes.Length == 0)
        {
            error = AppError.Validation("signatureImageBase64", "The signature image is empty.");
            return null;
        }

        if (bytes.LongLength > MaxSignatureBytes)
        {
            error = AppError.Validation("signatureImageBase64", "The signature image may be at most 1 MB.");
            return null;
        }

        if (!LoaPdfDocument.TryReadJpegSize(bytes, out _, out _))
        {
            error = AppError.Validation("signatureImageBase64", "The signature image is not a readable JPEG.");
            return null;
        }

        return bytes;
    }
}
