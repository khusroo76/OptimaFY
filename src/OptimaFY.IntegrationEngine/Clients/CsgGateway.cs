using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.IntegrationEngine.Clients;

public sealed class CsgOptions
{
    public const string SectionName = "Csg";

    /// <summary>Empty means "simulate the CSG call" (dev/demo); set it in every deployed environment.</summary>
    public string? BaseUrl { get; set; }

    public string? ApiKey { get; set; }

    /// <summary>Shared secret for the inbound acknowledgement webhook (HMAC-SHA256).</summary>
    public string? WebhookSecret { get; set; }

    public string HandoverPath { get; set; } = "/api/fy/handovers";
}

public sealed record CsgHandoverResult(string ExternalId);

public interface ICsgGateway
{
    Task<CsgHandoverResult> SendAsync(
        Guid caseId,
        string referenceNumber,
        CaseReportOutcome outcome,
        CancellationToken cancellationToken);
}

/// <summary>
/// HTTP client for CSG. When no base URL is configured it returns a simulated external id so the
/// handover flow can be exercised end-to-end without the counterpart system.
/// </summary>
public sealed class CsgGateway : ICsgGateway
{
    private readonly HttpClient _http;
    private readonly CsgOptions _options;
    private readonly ILogger<CsgGateway> _logger;

    public CsgGateway(HttpClient http, IOptions<CsgOptions> options, ILogger<CsgGateway> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            _http.BaseAddress = new Uri(_options.BaseUrl, UriKind.Absolute);

            if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                _http.DefaultRequestHeaders.Add("X-Api-Key", _options.ApiKey);
            }
        }
    }

    public async Task<CsgHandoverResult> SendAsync(
        Guid caseId,
        string referenceNumber,
        CaseReportOutcome outcome,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            _logger.LogInformation(
                "CSG base URL is not configured; simulating handover of case {Reference} ({Outcome})",
                referenceNumber, outcome);

            return new CsgHandoverResult($"sim-csg-{caseId:N}"[..20]);
        }

        var response = await _http.PostAsJsonAsync(
            _options.HandoverPath,
            new
            {
                caseReference = referenceNumber,
                outcome = outcome.ToString(),
                submittedAt = DateTimeOffset.UtcNow,
            },
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<CsgHandoverResult>(
            cancellationToken: cancellationToken);

        return payload ?? new CsgHandoverResult($"csg-{caseId:N}"[..20]);
    }
}
