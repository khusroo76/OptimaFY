using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// HTTP OCR provider: posts the document to the configured endpoint with the API key and mirrors the
/// answer. Any transport or shape failure returns a failed extraction; the document is still stored.
/// </summary>
public sealed class HttpDocumentOcrEngine : IDocumentOcrEngine
{
    private readonly HttpClient _http;
    private readonly OcrOptions _options;
    private readonly ILogger<HttpDocumentOcrEngine> _logger;

    public HttpDocumentOcrEngine(
        HttpClient http,
        IOptions<OcrOptions> options,
        ILogger<HttpDocumentOcrEngine> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {_options.ApiKey}");
        }
    }

    public async Task<DocumentOcrResult> ExtractAsync(
        DocumentOcrRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Endpoint))
        {
            return DocumentOcrResult.Failed("No OCR endpoint is configured.");
        }

        try
        {
            using var response = await _http.PostAsJsonAsync(
                _options.Endpoint,
                new
                {
                    documentId = request.DocumentId,
                    fileName = request.FileName,
                    contentType = request.ContentType,
                    checkCode = request.CheckCode,
                    contentBase64 = Convert.ToBase64String(request.Content),
                },
                EventSerializer.Options,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return DocumentOcrResult.Failed($"OCR provider answered {(int)response.StatusCode}.");
            }

            var result = await response.Content.ReadFromJsonAsync<DocumentOcrResult>(
                EventSerializer.Options, cancellationToken);

            return result ?? DocumentOcrResult.Failed("OCR provider returned an empty answer.");
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "OCR extraction failed for document {DocumentId}", request.DocumentId);

            return DocumentOcrResult.Failed("The OCR provider could not be reached.");
        }
    }
}
