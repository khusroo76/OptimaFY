using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseEngine.Clients;

/// <summary>
/// One check the client adopted, with the exact version its copy was frozen at. The family and the package
/// terms travel with it: the family is how the case reports, and the terms are what the applicant is quoted.
/// </summary>
public sealed record AdoptedCheck(
    string CheckCode,
    int Version,
    string Fingerprint,
    string? Family = null,
    bool IsOptional = false,
    decimal? UnitCost = null);

/// <summary>The case flow a client adopted: the global definition and the frozen version.</summary>
public sealed record AdoptedCaseflow(string DefinitionId, int Version, string Fingerprint);

/// <summary>The package a client subscribed to (D6): the sold unit, its version and its price.</summary>
public sealed record AdoptedPackage(
    string PackageCode,
    int Version,
    string Fingerprint,
    decimal Price,
    string Currency,
    IReadOnlyList<string> CheckCodes);

/// <summary>
/// What OptimumCore answers for one client: whether it may receive cases at all
/// (<see cref="IsReady"/>, and the <see cref="Missing"/> reasons when it may not) and the configuration
/// a new case must be pinned to.
/// </summary>
public sealed record ClientConfiguration(
    string ClientCode,
    bool IsActive,
    bool IsReady,
    IReadOnlyList<string> Missing,
    AdoptedCaseflow? Caseflow,
    IReadOnlyList<AdoptedCheck> Checks,
    AdoptedPackage? Package = null)
{
    /// <summary>Never null: a client with no adopted check serialises as an empty array.</summary>
    public IReadOnlyList<AdoptedCheck> AdoptedChecks => Checks ?? [];
}

public enum ClientConfigurationLookupStatus
{
    /// <summary>OptimumCore answered for this client.</summary>
    Found,

    /// <summary>OptimumCore has no client carrying this code.</summary>
    NotFound,

    /// <summary>The client master could not be reached, so nothing can be decided.</summary>
    Unavailable,
}

/// <summary>Outcome of asking OptimumCore for a client's configuration. Never throws.</summary>
public sealed record ClientConfigurationLookup(
    ClientConfigurationLookupStatus Status,
    ClientConfiguration? Configuration,
    string? Message = null)
{
    public static ClientConfigurationLookup Found(ClientConfiguration configuration) =>
        new(ClientConfigurationLookupStatus.Found, configuration);

    public static ClientConfigurationLookup NotFound(string message) =>
        new(ClientConfigurationLookupStatus.NotFound, null, message);

    public static ClientConfigurationLookup Unavailable(string message) =>
        new(ClientConfigurationLookupStatus.Unavailable, null, message);
}

/// <summary>
/// The client master's answer to "what is this client configured with?". CaseEngine reads it at the
/// moment a case starts so the case can be pinned to the versions that were live then, and so a client
/// that is inactive or incomplete can be refused before any check is dispatched.
/// </summary>
public interface IClientConfigurationSource
{
    Task<ClientConfigurationLookup> LookupAsync(string clientCode, CancellationToken cancellationToken);
}

/// <summary>
/// Reads the client's configuration from OptimumCore over the internal API key. Unlike the KAM scoping
/// lookup this one does not silently degrade: the caller is told whether the answer was
/// <see cref="ClientConfigurationLookupStatus.NotFound"/> or <see cref="ClientConfigurationLookupStatus.Unavailable"/>,
/// because both mean "the case cannot be pinned" for different reasons and the caller must decide.
/// </summary>
public sealed class ClientConfigurationClient : IClientConfigurationSource
{
    private readonly HttpClient _http;
    private readonly OptimumCoreOptions _options;
    private readonly ILogger<ClientConfigurationClient> _logger;

    public ClientConfigurationClient(
        HttpClient http,
        IOptions<OptimumCoreOptions> options,
        ILogger<ClientConfigurationClient> logger)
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

    public async Task<ClientConfigurationLookup> LookupAsync(
        string clientCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clientCode))
        {
            return ClientConfigurationLookup.NotFound("A client code is required.");
        }

        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return ClientConfigurationLookup.Unavailable(
                "OptimumCore:BaseUrl is not configured, so no client configuration can be read.");
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/internal/clients/by-code/{Uri.EscapeDataString(clientCode)}/configuration",
                cancellationToken);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return ClientConfigurationLookup.NotFound($"Client '{clientCode}' does not exist.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return ClientConfigurationLookup.Unavailable(
                    $"OptimumCore answered {(int)response.StatusCode} for client '{clientCode}'.");
            }

            var configuration = await response.Content.ReadFromJsonAsync<ClientConfiguration>(
                EventSerializer.Options, cancellationToken);

            return configuration is null
                ? ClientConfigurationLookup.Unavailable(
                    $"OptimumCore returned an empty configuration for client '{clientCode}'.")
                : ClientConfigurationLookup.Found(configuration);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "OptimumCore client configuration lookup failed for {ClientCode}", clientCode);

            return ClientConfigurationLookup.Unavailable(
                $"The client master could not be read for client '{clientCode}'.");
        }
    }
}
