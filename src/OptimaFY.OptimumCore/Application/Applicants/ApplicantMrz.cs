using System.Text;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Identity;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The seam between the API and whatever reads a passport's machine-readable zone. The scan route depends on
/// this, not on an engine, so a host can register an OCR-backed implementation (Tesseract or a document
/// service) without the route or the parser changing.
/// </summary>
public interface IMrzReader
{
    Task<Result<PassportMrzData>> ReadAsync(MrzScanRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// The shipped reader: it parses the zone from a <c>text/plain</c> payload (OCR in the browser, which is what
/// the applicant portal does) or from an explicit <c>mrzText</c> field. An image payload is refused with
/// <c>mrz_ocr_unavailable</c> rather than guessed at: this build ships no OCR engine, and a wrong expiry date
/// read from a photo is worse than a clear "send the zone text".
/// </summary>
public sealed class PassportMrzReader : IMrzReader
{
    public Task<Result<PassportMrzData>> ReadAsync(
        MrzScanRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(request.MrzText))
        {
            return Task.FromResult(PassportMrz.Parse(request.MrzText));
        }

        if (string.IsNullOrWhiteSpace(request.ContentBase64))
        {
            return Task.FromResult(Result<PassportMrzData>.Fail(AppError.Validation(
                "contentBase64", "A base64 document payload or the machine-readable text is required.")));
        }

        byte[] bytes;

        try
        {
            bytes = Convert.FromBase64String(StripDataUri(request.ContentBase64));
        }
        catch (FormatException)
        {
            return Task.FromResult(Result<PassportMrzData>.Fail(AppError.Validation(
                "contentBase64", "The payload is not valid base64.")));
        }

        if (bytes.Length == 0)
        {
            return Task.FromResult(Result<PassportMrzData>.Fail(AppError.Validation(
                "contentBase64", "The document payload is empty.")));
        }

        if (bytes.Length > ApplicantDocument.MaxBytes)
        {
            return Task.FromResult(Result<PassportMrzData>.Fail(
                ErrorCodes.DocumentTooLarge,
                $"A document may be at most {ApplicantDocument.MaxBytes / (1024 * 1024)} MB."));
        }

        var declared = (request.ContentType ?? string.Empty).Trim();

        if (declared.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || LooksLikeText(bytes))
        {
            return Task.FromResult(PassportMrz.Parse(Encoding.UTF8.GetString(bytes)));
        }

        return Task.FromResult(Result<PassportMrzData>.Fail(
            ErrorCodes.MrzOcrUnavailable,
            "The payload is an image and this host has no OCR engine configured. Read the zone in the client "
            + "and send it as text/plain (or in mrzText), or register an OCR-backed IMrzReader."));
    }

    /// <summary>A <c>data:image/png;base64,....</c> prefix is stripped so a browser can post its own string.</summary>
    private static string StripDataUri(string value)
    {
        var comma = value.IndexOf(',', StringComparison.Ordinal);

        return value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0
            ? value[(comma + 1)..]
            : value.Trim();
    }

    /// <summary>
    /// Text is printable ASCII and reads as lines; a JPEG/PNG/PDF starts with binary magic bytes, so the sniff
    /// separates the two without trusting the declared content type.
    /// </summary>
    private static bool LooksLikeText(byte[] bytes)
    {
        var window = Math.Min(bytes.Length, 512);

        for (var index = 0; index < window; index++)
        {
            var value = bytes[index];

            if (value is 9 or 10 or 13)
            {
                continue;
            }

            if (value is < 32 or > 126)
            {
                return false;
            }
        }

        return true;
    }
}
