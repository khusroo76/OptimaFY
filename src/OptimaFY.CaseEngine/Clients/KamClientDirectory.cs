using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Security;

namespace OptimaFY.CaseEngine.Clients;

/// <summary>
/// Asks OptimumCore which clients a key account manager owns. The mapping lives with the client master,
/// so CaseEngine reads it rather than keeping a second copy that could drift.
/// </summary>
public interface IKamClientDirectory
{
    /// <summary>
    /// The client codes the account manager owns, or null when the lookup could not be answered.
    /// Callers must treat null as "deny", never as "allow everything".
    /// </summary>
    Task<string[]?> GetClientCodesAsync(Guid agentId, CancellationToken cancellationToken);
}

public sealed class KamClientDirectory : IKamClientDirectory
{
    private readonly HttpClient _http;
    private readonly OptimumCoreOptions _options;
    private readonly ILogger<KamClientDirectory> _logger;

    public KamClientDirectory(
        HttpClient http,
        IOptions<OptimumCoreOptions> options,
        ILogger<KamClientDirectory> logger)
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

    public async Task<string[]?> GetClientCodesAsync(Guid agentId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return null;
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/internal/clients/kam/{agentId}/codes", cancellationToken);

            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<string[]>(cancellationToken)
                : null;
        }
        catch (Exception exception)
        {
            // Failing closed is the whole point: an unreachable directory must not widen a KAM's view.
            _logger.LogWarning(exception, "OptimumCore KAM client lookup failed for {AgentId}", agentId);

            return null;
        }
    }
}
