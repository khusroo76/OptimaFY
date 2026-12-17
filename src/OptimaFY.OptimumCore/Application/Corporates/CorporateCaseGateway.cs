using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Clients;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>Mirror of one case a corporate submitted, as CaseEngine's by-corporate surface answers it.</summary>
public sealed record CorporateCaseSummary(
    Guid CaseId,
    string ReferenceNumber,
    string? ClientCode,
    string Stage,
    string Status,
    string PortalStatus,
    string? PackageCode,
    DateTimeOffset SubmittedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    Guid? SubmittedByCorporateId = null,
    string? SubmittedByUserId = null,
    string? SubmittedByUserName = null,
    string? ApplicantName = null);

/// <summary>The by-corporate answer: every case one corporate submitted, newest first.</summary>
public sealed record CorporateCasesPayload(Guid CorporateId, IReadOnlyList<CorporateCaseSummary> Cases);

/// <summary>
/// OptimumCore's window onto the cases one corporate submitted through the portal (roadmap item 19, slice 5):
/// the corporate dashboard cards, the IMS corporate Applications tab and the ownership check of one reference.
/// </summary>
public interface ICorporateCaseGateway
{
    Task<Result<CorporateCasesPayload>> GetAsync(Guid corporateId, CancellationToken cancellationToken = default);

    Task<Result<ApplicantCaseDetail>> GetCaseAsync(
        Guid corporateId,
        string referenceNumber,
        CancellationToken cancellationToken = default);
}

/// <summary>Reads the internal by-corporate surface over the internal API key. Fails closed.</summary>
public sealed class CaseEngineCorporateCases : ICorporateCaseGateway
{
    private readonly HttpClient _http;
    private readonly CaseEngineOptions _options;
    private readonly ILogger<CaseEngineCorporateCases> _logger;

    public CaseEngineCorporateCases(
        HttpClient http,
        IOptions<CaseEngineOptions> options,
        ILogger<CaseEngineCorporateCases> logger)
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

    public async Task<Result<CorporateCasesPayload>> GetAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Result<CorporateCasesPayload>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not configured.");
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/internal/cases/by-corporate/{corporateId:D}", cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<CorporateCasesPayload>.Fail(
                    ErrorCodes.DependencyUnavailable,
                    $"CaseEngine answered {(int)response.StatusCode}.");
            }

            var cases = await response.Content.ReadFromJsonAsync<CorporateCasesPayload>(
                EventSerializer.Options, cancellationToken);

            return cases is null
                ? Result<CorporateCasesPayload>.Fail(
                    ErrorCodes.DependencyUnavailable, "CaseEngine returned an empty answer.")
                : Result<CorporateCasesPayload>.Ok(cases);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine by-corporate lookup failed for {CorporateId}", corporateId);

            return Result<CorporateCasesPayload>.Fail(
                ErrorCodes.DependencyUnavailable,
                "CaseEngine is not reachable, so the corporate's cases cannot be read.");
        }
    }

    public async Task<Result<ApplicantCaseDetail>> GetCaseAsync(
        Guid corporateId,
        string referenceNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not configured.");
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/internal/cases/by-corporate/{corporateId:D}/by-reference/{Uri.EscapeDataString(referenceNumber)}",
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<ApplicantCaseDetail>.Fail(
                    response.StatusCode == System.Net.HttpStatusCode.NotFound
                        ? ErrorCodes.NotFound
                        : ErrorCodes.DependencyUnavailable,
                    $"Case '{referenceNumber}' does not exist.");
            }

            var detail = await response.Content.ReadFromJsonAsync<CaseEngineCase>(
                EventSerializer.Options, cancellationToken);

            return detail is null
                ? Result<ApplicantCaseDetail>.Fail(
                    ErrorCodes.NotFound, $"Case '{referenceNumber}' does not exist.")
                : Result<ApplicantCaseDetail>.Ok(new ApplicantCaseDetail(
                    detail.Id,
                    detail.ReferenceNumber,
                    detail.ApplicantId,
                    detail.ApplicantName,
                    detail.ApplicantEmail,
                    detail.SubjectName,
                    detail.Stage,
                    detail.Status,
                    detail.PortalStatus,
                    detail.OwnerAgentId,
                    detail.SubmittedAt,
                    detail.ActivatedAt,
                    detail.LastTransitionAt,
                    detail.ClosedAt,
                    detail.InsufficiencyReason,
                    detail.CustomerId,
                    detail.PackageCode,
                    detail.QuoteTotal,
                    detail.PackageCurrency,
                    (detail.Checks ?? []).Select(check => new ApplicantCaseCheck(
                        check.CheckCode,
                        check.Family,
                        check.Stage,
                        check.Status,
                        check.Result,
                        check.MlrGapReason,
                        check.StartedAt,
                        check.CompletedAt)).ToArray()));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine corporate case lookup failed for {Reference}", referenceNumber);

            return Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.DependencyUnavailable,
                "CaseEngine is not reachable, so the case cannot be read.");
        }
    }
}