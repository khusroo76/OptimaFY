using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Time;

namespace OptimaFY.Core.Domain.Sla;

/// <summary>Where a clock reads the customer's TAT agreement from, and what to do when it cannot.</summary>
public sealed class TatAgreementOptions
{
    public const string SectionName = "Tat";

    /// <summary>OptimumCore base address. The agreement is authored there and read here.</summary>
    public string OptimumCoreUrl { get; set; } = "http://localhost:5080";

    /// <summary>Route of the internal read, with <c>{0}</c> standing for the client code.</summary>
    public string Route { get; set; } = "/api/v1/core/tat-agreements/{0}";

    /// <summary>Header the machine-to-machine read authenticates with.</summary>
    public string InternalApiKeyHeader { get; set; } = "X-Internal-Api-Key";

    public string InternalApiKey { get; set; } = string.Empty;

    /// <summary>How long one agreement is kept in memory. A minute is short enough for a change to land.</summary>
    public int CacheSeconds { get; set; } = 60;

    /// <summary>
    /// When the read fails the clock still runs - on the house baseline. A customer's TAT is contract data,
    /// and a contract dispute must never stop a case from being measured.
    /// </summary>
    public bool FallBackToHouseDefault { get; set; } = true;
}

/// <summary>The one question the clocks ask about a customer.</summary>
public interface ITatAgreementSource
{
    /// <summary>
    /// The agreement that applies to <paramref name="clientCode"/>. Never returns null: a client without an
    /// agreement (or an unreachable OptimumCore) falls back to the house baseline built on the service's own
    /// working week.
    /// </summary>
    Task<TatAgreement> ResolveAsync(string? clientCode, CancellationToken cancellationToken = default);

    /// <summary>
    /// The client's own agreement, or <c>null</c> when OptimumCore has none (or cannot be reached). A caller
    /// that has a fallback of its own - the insufficiency engine has local profiles - uses this so it can tell
    /// "nobody authored a TAT" from "the house baseline".
    /// </summary>
    Task<TatAgreement?> TryResolveAsync(string? clientCode, CancellationToken cancellationToken = default);

    /// <summary>The house baseline, for callers that have no client at all.</summary>
    TatAgreement Default { get; }
}

/// <summary>
/// A source that has no client agreement at all. The engines use it in tests and in a deployment that has no
/// OptimumCore; it reports "nobody authored a TAT" honestly (<see cref="TryResolveAsync"/> returns null) and
/// answers the house baseline when asked.
/// </summary>
public sealed class NullTatAgreementSource : ITatAgreementSource
{
    public static NullTatAgreementSource Instance { get; } = new();

    public TatAgreement Default => TatAgreement.Default();

    public Task<TatAgreement> ResolveAsync(string? clientCode, CancellationToken cancellationToken = default) =>
        Task.FromResult(Default with { CustomerId = TatAgreement.NormalizeCustomerId(clientCode) });

    public Task<TatAgreement?> TryResolveAsync(string? clientCode, CancellationToken cancellationToken = default) =>
        Task.FromResult<TatAgreement?>(null);
}

/// <summary>
/// Reads the client's agreement from OptimumCore, where the key account manager authors it, and caches it
/// briefly. The cache is keyed by client code and holds the parsed document, so a burst of case events for one
/// client costs one HTTP call.
/// </summary>
public sealed class TatAgreementClient : ITatAgreementSource
{
    private readonly HttpClient _http;
    private readonly TatAgreementOptions _options;
    private readonly ConcurrentDictionary<string, (TatAgreement Agreement, DateTimeOffset LoadedAt)> _cache = new();

    public TatAgreementClient(
        HttpClient http,
        IOptions<TatAgreementOptions> options,
        IWorkingDayCalendar calendar)
    {
        _http = http;
        _options = options.Value;

        Default = TatAgreement.Default(WorkingWeek.From(calendar.Options));

        if (_http.BaseAddress is null && Uri.TryCreate(_options.OptimumCoreUrl, UriKind.Absolute, out var address))
        {
            _http.BaseAddress = address;
        }

        if (!string.IsNullOrWhiteSpace(_options.InternalApiKey))
        {
            _http.DefaultRequestHeaders.TryAddWithoutValidation(_options.InternalApiKeyHeader, _options.InternalApiKey);
        }
    }

    public TatAgreement Default { get; }

    public async Task<TatAgreement> ResolveAsync(string? clientCode, CancellationToken cancellationToken = default)
    {
        var key = TatAgreement.NormalizeCustomerId(clientCode);
        var resolved = await TryResolveAsync(key, cancellationToken);

        return resolved ?? Default with { CustomerId = key };
    }

    public async Task<TatAgreement?> TryResolveAsync(string? clientCode, CancellationToken cancellationToken = default)
    {
        var key = TatAgreement.NormalizeCustomerId(clientCode);

        if (key.Length == 0)
        {
            return null;
        }

        var ttl = TimeSpan.FromSeconds(Math.Max(0, _options.CacheSeconds));

        if (_cache.TryGetValue(key, out var cached)
            && ttl > TimeSpan.Zero
            && DateTimeOffset.UtcNow - cached.LoadedAt < ttl)
        {
            return cached.Agreement;
        }

        var agreement = await FetchAsync(key, cancellationToken);

        if (agreement is not null && ttl > TimeSpan.Zero)
        {
            _cache[key] = (agreement, DateTimeOffset.UtcNow);
        }

        return agreement;
    }

    private async Task<TatAgreement?> FetchAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(
                string.Format(_options.Route, Uri.EscapeDataString(key)), cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                return _options.FallBackToHouseDefault
                    ? null
                    : throw new HttpRequestException(
                        $"OptimumCore answered {(int)response.StatusCode} for the TAT agreement of '{key}'.");
            }

            return await response.Content.ReadFromJsonAsync<TatAgreement>(cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            if (!_options.FallBackToHouseDefault)
            {
                throw;
            }

            return null;
        }
    }
}
