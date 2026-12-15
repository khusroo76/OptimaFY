using System.Text.Json;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>Configuration for the OCR provider: <c>Stub</c> (default) or <c>Http</c>.</summary>
public sealed class OcrOptions
{
    public const string SectionName = "Ocr";

    public string Provider { get; set; } = "Stub";

    public string? Endpoint { get; set; }

    public string? ApiKey { get; set; }

    public int TimeoutSeconds { get; set; } = 20;
}

public sealed record DocumentOcrRequest(
    Guid DocumentId,
    string FileName,
    string ContentType,
    string CheckCode,
    byte[] Content);

/// <summary>
/// What the OCR provider read from a document. <c>DocumentType</c> is the detected identity/document
/// class (for example <c>PASSPORT</c>); <c>Fields</c> are values keyed by check field code; <c>Flags</c>
/// are provider warnings. A provider failure is data (<c>Succeeded=false</c>), never an upload refusal.
/// </summary>
public sealed record DocumentOcrResult(
    bool Succeeded,
    string? DocumentType = null,
    IReadOnlyDictionary<string, JsonElement>? Fields = null,
    IReadOnlyList<string>? Flags = null,
    string? Error = null)
{
    public static DocumentOcrResult Failed(string error) => new(false, Error: error);
}

/// <summary>
/// The seam between the applicant portal and whatever reads documents. The default implementation is a
/// deterministic in-repo stub (MRZ zone text is parsed with the identity-document parser); a deployment
/// can plug an HTTP provider without touching the upload flow.
/// </summary>
public interface IDocumentOcrEngine
{
    Task<DocumentOcrResult> ExtractAsync(DocumentOcrRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Deterministic OCR stub for development and tests. It reads MRZ lines when the bytes contain printable
/// zone text (the same parser identity-document scanning uses) and otherwise reports an empty, successful
/// extraction. No native binary, no network, same answer for the same bytes.
/// </summary>
public sealed class StubDocumentOcrEngine : IDocumentOcrEngine
{
    private readonly IMrzReader _mrz;

    public StubDocumentOcrEngine(IMrzReader mrz) => _mrz = mrz;

    public async Task<DocumentOcrResult> ExtractAsync(
        DocumentOcrRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!LooksLikeText(request.Content))
        {
            return new DocumentOcrResult(true);
        }

        var text = System.Text.Encoding.UTF8.GetString(request.Content).Trim();

        var parsed = await _mrz.ReadAsync(new MrzScanRequest(MrzText: text), cancellationToken);

        if (parsed.IsFailure)
        {
            return new DocumentOcrResult(true, Flags: ["mrz-unreadable"]);
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        void Put(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                fields[key] = JsonSerializer.SerializeToElement(value);
            }
        }

        Put("documentNumber", parsed.Value.DocumentNumber);
        Put("surname", parsed.Value.Surname);
        Put("givenNames", parsed.Value.GivenNames);
        Put("nationality", parsed.Value.Nationality);
        Put("dateOfBirth", parsed.Value.DateOfBirth.ToString("yyyy-MM-dd"));
        Put("expiryDate", parsed.Value.ExpiryDate.ToString("yyyy-MM-dd"));
        Put("sex", parsed.Value.Sex);

        return new DocumentOcrResult(true, "PASSPORT", fields, []);
    }

    private static bool LooksLikeText(byte[] content)
    {
        if (content.Length < 30)
        {
            return false;
        }

        // MRZ lines are upper-case letters, digits and '<'; non-ASCII bytes mean this is not zone text.
        return content.All(value => value is (>= 0x20 and <= 0x7E) or (byte)'\n' or (byte)'\r' or (byte)'\t');
    }
}

/// <summary>
/// The OCR hints a client's frozen check definition can carry: an optional <c>ocrExtract</c> object
/// naming the document types the check expects. A check without the flag falls back to the MRZ-capable
/// document types (passport, national id, residence permit).
/// </summary>
public static class CheckOcrHints
{
    private static readonly string[] MrzCapableTypes = ["PASSPORT", "NATIONAL_ID", "RESIDENCE_PERMIT"];

    public static IReadOnlyList<string> ExpectedDocumentTypes(string? definitionJson)
    {
        if (string.IsNullOrWhiteSpace(definitionJson))
        {
            return MrzCapableTypes;
        }

        try
        {
            using var document = JsonDocument.Parse(definitionJson);

            if (document.RootElement.TryGetProperty("ocrExtract", out var extract)
                && extract.ValueKind == JsonValueKind.Object
                && extract.TryGetProperty("documentTypes", out var types)
                && types.ValueKind == JsonValueKind.Array)
            {
                var named = types.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString()!.Trim().ToUpperInvariant())
                    .Where(item => item.Length > 0)
                    .ToArray();

                if (named.Length > 0)
                {
                    return named;
                }
            }
        }
        catch (JsonException)
        {
            // A definition with a non-JSON body cannot carry hints; fall back to the MRZ defaults.
        }

        return MrzCapableTypes;
    }
}
