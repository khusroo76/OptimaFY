using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Application.Clients;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>Mirror of one case of an applicant, as CaseEngine's internal surface answers it.</summary>
public sealed record ApplicantCase(
    Guid CaseId,
    string ReferenceNumber,
    string? ClientCode,
    string Stage,
    string Status,
    string PortalStatus,
    string? PackageCode,
    DateTimeOffset SubmittedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt)
{
    /// <summary>
    /// Mirrors CaseEngine's open filter: Finalised, HandedToQa and Cancelled are terminal; everything else is a
    /// case in flight, which is what locks the applicant's profile details.
    /// </summary>
    public bool IsOpen => !IsTerminal(Stage);

    public static bool IsTerminal(string? stage) => stage?.Trim().ToLowerInvariant() switch
    {
        "finalised" or "finalized" or "handedtoqa" or "cancelled" or "canceled" => true,
        _ => false,
    };
}

public sealed record ApplicantCases(IReadOnlyList<ApplicantCase> Cases)
{
    public int Count => Cases.Count;

    public bool HasOpenCase => Cases.Any(item => item.IsOpen);
}

/// <summary>
/// OptimumCore's window onto an applicant's cases in CaseEngine. Two things need it: the dashboard (list the
/// cases and their current status) and the profile lock (refuse an edit while a case is in flight).
/// </summary>
public interface IApplicantCaseGateway
{
    Task<Result<ApplicantCases>> GetAsync(Guid applicantId, CancellationToken cancellationToken = default);
}

/// <summary>Reads the internal by-applicant surface over the internal API key. Fails closed.</summary>
public sealed class CaseEngineApplicantCases : IApplicantCaseGateway
{
    private readonly HttpClient _http;
    private readonly CaseEngineOptions _options;
    private readonly ILogger<CaseEngineApplicantCases> _logger;

    public CaseEngineApplicantCases(
        HttpClient http,
        IOptions<CaseEngineOptions> options,
        ILogger<CaseEngineApplicantCases> logger)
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

    public async Task<Result<ApplicantCases>> GetAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Unavailable("CaseEngine is not configured.");
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/internal/cases/by-applicant/{applicantId:D}", cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Unavailable($"CaseEngine answered {(int)response.StatusCode}.");
            }

            var cases = await response.Content.ReadFromJsonAsync<ApplicantCases>(
                EventSerializer.Options, cancellationToken);

            return cases is null
                ? Unavailable("CaseEngine returned an empty answer.")
                : Result<ApplicantCases>.Ok(cases);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine by-applicant lookup failed for {ApplicantId}", applicantId);

            return Unavailable();
        }
    }

    private static Result<ApplicantCases> Unavailable(string detail = "no detail") =>
        Result<ApplicantCases>.Fail(ErrorCodes.DependencyUnavailable,
            $"CaseEngine is not reachable, so the applicant's cases cannot be read ({detail}).");
}
