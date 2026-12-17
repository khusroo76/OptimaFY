using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>Where CaseEngine lives, for the guards that need case state.</summary>
public sealed class CaseEngineOptions
{
    public const string SectionName = "CaseEngine";

    public string? BaseUrl { get; set; }

    public string? InternalApiKey { get; set; }
}

/// <summary>Mirror of CaseEngine's in-flight filter.</summary>
public sealed record InFlightCaseQuery(
    string? ClientCode = null,
    string? DefinitionId = null,
    string? CheckCode = null);

/// <summary>Mirror of one in-flight case.</summary>
public sealed record InFlightCase(
    Guid CaseId,
    string ReferenceNumber,
    string? ClientCode,
    string Stage,
    string? DefinitionId,
    int? DefinitionVersion,
    IReadOnlyList<string> CheckCodes,
    bool IsPinned);

/// <summary>Mirror of the in-flight answer.</summary>
public sealed record InFlightCases(IReadOnlyList<InFlightCase> Cases)
{
    public int Count => Cases.Count;
}

/// <summary>Mirror of CaseEngine's count-by-client answer: every case, and the in-flight ones among them.</summary>
public sealed record ClientCaseCounts(int Total, int InFlight);

/// <summary>
/// The client master's window onto the case engine. Two guards and one command need it:
/// <list type="number">
///   <item>a global definition cannot be retired while a case is in flight on it;</item>
///   <item>a client cannot lose its key account manager while it has cases in flight, because that is
///     what would orphan them mid-flight;</item>
///   <item>deactivating a client deactivates its in-flight cases.</item>
/// </list>
/// Every call fails closed: an unreachable case engine refuses the operation rather than allowing it.
/// That is deliberate - a guard that cannot see the cases it protects is not a guard.
/// </summary>
public interface IInFlightCaseGateway
{
    Task<Result<InFlightCases>> GetAsync(InFlightCaseQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// The client's case counts - every case it has, and how many are still in flight (roadmap item 18). One
    /// number per row, so the client counters do not pull the case list to count it.
    /// </summary>
    Task<Result<ClientCaseCounts>> CountAsync(string clientCode, CancellationToken cancellationToken);

    Task<Result<int>> DeactivateClientAsync(
        string clientCode,
        string reason,
        CancellationToken cancellationToken);
}

/// <summary>Reads the in-flight surface and drives the deactivation command over the internal API key.</summary>
public sealed class CaseEngineInFlightCases : IInFlightCaseGateway
{
    private readonly HttpClient _http;
    private readonly CaseEngineOptions _options;
    private readonly ILogger<CaseEngineInFlightCases> _logger;

    public CaseEngineInFlightCases(
        HttpClient http,
        IOptions<CaseEngineOptions> options,
        ILogger<CaseEngineInFlightCases> logger)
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

    public async Task<Result<InFlightCases>> GetAsync(
        InFlightCaseQuery query,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Unavailable();
        }

        var filters = new List<string>();

        if (!string.IsNullOrWhiteSpace(query.ClientCode))
        {
            filters.Add($"clientCode={Uri.EscapeDataString(query.ClientCode)}");
        }

        if (!string.IsNullOrWhiteSpace(query.DefinitionId))
        {
            filters.Add($"definitionId={Uri.EscapeDataString(query.DefinitionId)}");
        }

        if (!string.IsNullOrWhiteSpace(query.CheckCode))
        {
            filters.Add($"checkCode={Uri.EscapeDataString(query.CheckCode)}");
        }

        var url = filters.Count == 0
            ? "/internal/cases/in-flight"
            : "/internal/cases/in-flight?" + string.Join("&", filters);

        try
        {
            using var response = await _http.GetAsync(url, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Unavailable($"CaseEngine answered {(int)response.StatusCode}.");
            }

            var cases = await response.Content.ReadFromJsonAsync<InFlightCases>(
                EventSerializer.Options, cancellationToken);

            return cases is null
                ? Unavailable("CaseEngine returned an empty in-flight answer.")
                : Result<InFlightCases>.Ok(cases);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine in-flight lookup failed");

            return Unavailable();
        }
    }

    public async Task<Result<ClientCaseCounts>> CountAsync(
        string clientCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Result<ClientCaseCounts>.Fail(ErrorCodes.DependencyUnavailable,
                "CaseEngine is not configured, so the client's cases cannot be counted.");
        }

        var url = $"/internal/cases/counts?clientCode={Uri.EscapeDataString(clientCode)}";

        try
        {
            using var response = await _http.GetAsync(url, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<ClientCaseCounts>.Fail(ErrorCodes.DependencyUnavailable,
                    $"CaseEngine answered {(int)response.StatusCode}.");
            }

            var counts = await response.Content.ReadFromJsonAsync<ClientCaseCounts>(
                EventSerializer.Options, cancellationToken);

            return counts is null
                ? Result<ClientCaseCounts>.Fail(ErrorCodes.DependencyUnavailable,
                    "CaseEngine returned an empty count.")
                : Result<ClientCaseCounts>.Ok(counts);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine case count failed for {ClientCode}", clientCode);

            return Result<ClientCaseCounts>.Fail(ErrorCodes.DependencyUnavailable,
                "CaseEngine is not reachable, so the client's cases cannot be counted.");
        }
    }

    public async Task<Result<int>> DeactivateClientAsync(
        string clientCode,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Result<int>.Fail(ErrorCodes.DependencyUnavailable,
                "CaseEngine is not configured, so the client's cases cannot be deactivated.");
        }

        try
        {
            using var response = await _http.PostAsJsonAsync(
                $"/internal/cases/clients/{Uri.EscapeDataString(clientCode)}/deactivate",
                new { reason },
                EventSerializer.Options,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<int>.Fail(ErrorCodes.DependencyUnavailable,
                    $"CaseEngine refused to deactivate the cases of '{clientCode}' " +
                    $"({(int)response.StatusCode}); the client was left active.");
            }

            var result = await response.Content.ReadFromJsonAsync<ClientDeactivation>(
                EventSerializer.Options, cancellationToken);

            return Result<int>.Ok(result?.Cancelled ?? 0);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine client deactivation failed for {ClientCode}", clientCode);

            return Result<int>.Fail(ErrorCodes.DependencyUnavailable,
                $"CaseEngine could not be reached to deactivate the cases of '{clientCode}'; " +
                "the client was left active.");
        }
    }

    private static Result<InFlightCases> Unavailable(string? detail = null) =>
        Result<InFlightCases>.Fail(ErrorCodes.DependencyUnavailable,
            "CaseEngine is not reachable, so in-flight cases cannot be counted; " +
            "the operation was refused." + (detail is null ? string.Empty : $" ({detail})"));

    /// <summary>Mirror of CaseEngine's deactivation answer.</summary>
    private sealed record ClientDeactivation(string ClientCode, int Cancelled);
}
