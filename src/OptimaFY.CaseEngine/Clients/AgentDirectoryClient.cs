using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseEngine.Clients;

public sealed class OptimumCoreOptions
{
    public const string SectionName = "OptimumCore";

    /// <summary>OptimumCore base address; when empty auto-assignment falls back to the configured agent.</summary>
    public string? BaseUrl { get; set; }

    public string? InternalApiKey { get; set; }
}

public interface IAgentDirectoryClient
{
    /// <summary>Agent with the lowest open caseload holding the role, or null when Identity is unreachable.</summary>
    Task<string?> SelectAgentAsync(string role, CancellationToken cancellationToken);
}

/// <summary>
/// Asks IdentityEngine for the next agent. The roster stays in Identity; CaseEngine only stores the
/// chosen owner id, so auto-assignment never duplicates the directory.
/// </summary>
public sealed class AgentDirectoryClient : IAgentDirectoryClient
{
    private readonly HttpClient _http;
    private readonly OptimumCoreOptions _options;
    private readonly ILogger<AgentDirectoryClient> _logger;

    public AgentDirectoryClient(
        HttpClient http,
        IOptions<OptimumCoreOptions> options,
        ILogger<AgentDirectoryClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            _http.BaseAddress = new Uri(_options.BaseUrl, UriKind.Absolute);
        }

        if (!string.IsNullOrWhiteSpace(_options.InternalApiKey))
        {
            _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Api-Key", _options.InternalApiKey);
        }
    }

    public async Task<string?> SelectAgentAsync(string role, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return null;
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/api/agents/next?role={Uri.EscapeDataString(role)}", cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<AgentEnvelope>(
                EventSerializer.Options, cancellationToken);

            return payload?.Value?.Id;
        }
        catch (Exception exception)
        {
            // Cases must still be assignable when Identity is down; the caller falls back.
            _logger.LogWarning(exception, "OptimumCore roster lookup failed for role {Role}", role);
            return null;
        }
    }

    private sealed record AgentEnvelope(bool Success, AgentValue? Value, JsonElement? Status);

    private sealed record AgentValue(string Id, string EmployeeCode, int OpenCaseload);
}
