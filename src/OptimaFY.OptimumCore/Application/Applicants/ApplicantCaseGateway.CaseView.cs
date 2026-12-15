using System.Net.Http.Json;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class CaseEngineApplicantCases
{
    public async Task<Result<ApplicantCaseDetail>> GetCaseAsync(
        Guid applicantId,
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
                $"/internal/cases/by-applicant/{applicantId:D}/by-reference/{Uri.EscapeDataString(referenceNumber)}",
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<ApplicantCaseDetail>.Fail(
                    await ReadFailureAsync(response, cancellationToken));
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
            _logger.LogWarning(exception, "CaseEngine case lookup failed for {Reference}", referenceNumber);

            return Result<ApplicantCaseDetail>.Fail(ErrorCodes.DependencyUnavailable,
                "CaseEngine is not reachable, so the case cannot be read.");
        }
    }
}
