using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseEngine.Clients;

/// <summary>
/// One check the intake resolved, exactly as OptimumCore answered it: the frozen schema (so CaseEngine
/// validates without a round trip, D2), the family to report under, and the package terms that priced it.
/// </summary>
public sealed record ResolvedIntakeCheck(
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string Family,
    int Version,
    string Fingerprint,
    bool IsOptional,
    decimal? UnitCost,
    bool InPackage,
    string DefinitionJson);

public sealed record IntakeKeywordMatch(string CheckCode, string Keyword);

/// <summary>OptimumCore's answer to "which checks would this client run, and what does it cost?".</summary>
public sealed record IntakeResolution(
    string ClientCode,
    string? PackageCode,
    int? PackageVersion,
    string? PackageFingerprint,
    decimal PackagePrice,
    string Currency,
    IReadOnlyList<ResolvedIntakeCheck> Checks,
    decimal QuoteTotal,
    IReadOnlyList<IntakeKeywordMatch> MatchedKeywords)
{
    /// <summary>Never null: a resolution with no checks is refused before it gets this far.</summary>
    public IReadOnlyList<ResolvedIntakeCheck> ResolvedChecks => Checks ?? [];

    public IReadOnlyList<IntakeKeywordMatch> Keywords => MatchedKeywords ?? [];
}

/// <summary>What CaseEngine asks the resolver. Mirrors the OptimumCore contract one-for-one.</summary>
public sealed record IntakeResolveRequest(
    string ClientCode,
    string? PackageCode = null,
    IReadOnlyList<string>? RequestedChecks = null,
    IReadOnlyList<string>? SelectedOptionalChecks = null,
    string? FreeText = null,
    string? Locale = null);

public enum IntakeResolveStatus
{
    /// <summary>OptimumCore named the checks; the case may be created.</summary>
    Resolved,

    /// <summary>OptimumCore refused, with a code and a message the caller must pass on.</summary>
    Rejected,

    /// <summary>OptimumCore could not be reached, so nothing can be decided.</summary>
    Unavailable,
}

public sealed record IntakeResolveResult(
    IntakeResolveStatus Status,
    IntakeResolution? Resolution,
    string? Code = null,
    string? Message = null)
{
    public static IntakeResolveResult Resolved(IntakeResolution resolution) =>
        new(IntakeResolveStatus.Resolved, resolution);

    public static IntakeResolveResult Rejected(string? code, string message) =>
        new(IntakeResolveStatus.Rejected, null, code, message);

    public static IntakeResolveResult Unavailable(string message) =>
        new(IntakeResolveStatus.Unavailable, null, ErrorCodes.DependencyUnavailable, message);
}

/// <summary>
/// The only call the new pipeline makes into OptimumCore. It fails closed in every direction: an empty or
/// unreachable answer is a refusal to start the case, never a case that runs with no checks.
/// </summary>
public interface IIntakeResolver
{
    Task<IntakeResolveResult> ResolveAsync(
        IntakeResolveRequest request,
        CancellationToken cancellationToken);
}

public sealed class IntakeResolverClient : IIntakeResolver
{
    private readonly HttpClient _http;
    private readonly OptimumCoreOptions _options;
    private readonly ILogger<IntakeResolverClient> _logger;

    public IntakeResolverClient(
        HttpClient http,
        IOptions<OptimumCoreOptions> options,
        ILogger<IntakeResolverClient> logger)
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

    public async Task<IntakeResolveResult> ResolveAsync(
        IntakeResolveRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ClientCode))
        {
            return IntakeResolveResult.Rejected(
                ErrorCodes.ValidationFailed, "A client code is required.");
        }

        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return IntakeResolveResult.Unavailable(
                "OptimumCore:BaseUrl is not configured, so no intake can be resolved.");
        }

        try
        {
            using var response = await _http.PostAsJsonAsync(
                "/internal/intake/resolve", request, EventSerializer.Options, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var problem = await response.Content.ReadFromJsonAsync<InternalProblem>(
                    EventSerializer.Options, cancellationToken);

                // A refusal is a business answer (unknown client, unready client, bad check): pass its code
                // on unchanged, so the applicant sees what the catalogue actually answered.
                return problem?.Code is { Length: > 0 } code
                    && response.StatusCode != System.Net.HttpStatusCode.ServiceUnavailable
                    ? IntakeResolveResult.Rejected(code, problem.Detail ?? problem.Title ?? code)
                    : IntakeResolveResult.Unavailable(
                        $"OptimumCore answered {(int)response.StatusCode} for the intake resolve.");
            }

            var resolution = await response.Content.ReadFromJsonAsync<IntakeResolution>(
                EventSerializer.Options, cancellationToken);

            return resolution is null || resolution.ResolvedChecks.Count == 0
                ? IntakeResolveResult.Unavailable(
                    $"OptimumCore resolved no checks for client '{request.ClientCode}'.")
                : IntakeResolveResult.Resolved(resolution);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception,
                "OptimumCore intake resolve failed for {ClientCode}", request.ClientCode);

            return IntakeResolveResult.Unavailable(
                $"The intake could not be resolved for client '{request.ClientCode}'.");
        }
    }

    private sealed record InternalProblem(string? Title, string? Detail, string? Code);
}
