using System.Net.Http.Json;
using System.Text.Json;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class CaseEngineApplicantCases
{
    public async Task<Result<ApplicantCaseCreated>> SubmitIntakeAsync(
        ApplicantIntakeRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Result<ApplicantCaseCreated>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not configured.");
        }

        try
        {
            using var response = await _http.PostAsJsonAsync(
                "/internal/cases/intake", request, EventSerializer.Options, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<ApplicantCaseCreated>.Fail(
                    await ReadFailureAsync(response, cancellationToken));
            }

            var created = await response.Content.ReadFromJsonAsync<CaseEngineCase>(
                EventSerializer.Options, cancellationToken);

            return created is null
                ? Result<ApplicantCaseCreated>.Fail(
                    ErrorCodes.DependencyUnavailable, "CaseEngine returned an empty answer.")
                : Result<ApplicantCaseCreated>.Ok(new ApplicantCaseCreated(
                    created.Id,
                    created.ReferenceNumber,
                    created.ApplicantId,
                    created.Stage,
                    created.Status,
                    created.PortalStatus,
                    created.PackageCode,
                    created.QuoteTotal,
                    created.PackageCurrency,
                    created.SubmittedAt));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CaseEngine intake failed for applicant {ApplicantId}", request.ApplicantId);

            return Result<ApplicantCaseCreated>.Fail(ErrorCodes.DependencyUnavailable,
                "CaseEngine is not reachable, so the case could not be created.");
        }
    }

    private static async Task<AppError> ReadFailureAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var envelope = JsonSerializer.Deserialize<GatewayFailureEnvelope>(body, EventSerializer.Options);
            var validation = envelope?.ValidationErrors?
                .GroupBy(item => item.Field, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(item => item.Message).ToArray());

            if (validation is { Count: > 0 })
            {
                return AppError.Validation(validation);
            }

            var description = envelope?.Status?.Description ?? string.Empty;
            var separator = description.IndexOf(':', StringComparison.Ordinal);

            return separator > 0
                ? AppError.Create(description[..separator].Trim(), description[(separator + 1)..].Trim())
                : AppError.Create(
                    ErrorCodes.DependencyUnavailable,
                    description.Length > 0 ? description : $"CaseEngine answered {(int)response.StatusCode}.");
        }
        catch (Exception)
        {
            return AppError.Create(
                ErrorCodes.DependencyUnavailable, $"CaseEngine answered {(int)response.StatusCode}.");
        }
    }
}
