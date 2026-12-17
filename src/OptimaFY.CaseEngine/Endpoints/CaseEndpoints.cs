using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;

namespace OptimaFY.CaseEngine.Endpoints;

public static class CaseEndpoints
{
    public static IEndpointRouteBuilder MapCaseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var cases = endpoints.MapGroup("/api/cases").WithTags("Cases");

        cases.MapPost("/", SubmitAsync)
            .RequireAuthorization(Policies.Applicant)
            .WithName("SubmitCase")
            .Produces<ApiResponse<CaseResponse>>(StatusCodes.Status201Created);

        // The 1..N intake: base64 documents, validated against the frozen schemas the resolve returns, then
        // pinned to the client's package and dispatched. Every refusal happens before the case exists.
        cases.MapPost("/intake", IntakeAsync)
            .RequireAuthorization(Policies.Applicant)
            .WithName("IntakeCase")
            .Produces<ApiResponse<CaseResponse>>(StatusCodes.Status201Created);

        cases.MapGet("/{caseId:guid}", GetAsync)
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("GetCase");

        cases.MapGet("/by-reference/{reference}", GetByReferenceAsync)
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("GetCaseByReference");

        cases.MapGet("/", ListAsync)
            .RequireAuthorization(Policies.CaseDeskRead)
            .WithName("ListCases");

        cases.MapPost("/{caseId:guid}/assign", AssignAsync)
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("AssignCase");

        cases.MapPost("/{caseId:guid}/activate", ActivateAsync)
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("ActivateCase");

        cases.MapPost("/{caseId:guid}/transitions/{trigger}", TransitionAsync)
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("TransitionCase");

        // Machine-to-machine: a check reporting a terminal result. The check code is the identity; the
        // legacy '/spokes/{spoke}' route stays as an alias for callers that predate check codes.
        endpoints.MapPost("/internal/cases/{caseId:guid}/checks/{checkCode}/result", RecordCheckResultAsync)
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("RecordCheckResult");

        endpoints.MapPost("/internal/cases/{caseId:guid}/spokes/{spoke}/result", RecordLegacySpokeResultAsync)
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("RecordSpokeResult");

        // Machine-to-machine, the other way: OptimumCore asks CaseEngine what is still in flight before
        // it retires a definition or moves a client between account managers, and tells it when a client
        // has been deactivated.
        endpoints.MapGet("/internal/cases/in-flight", async (
                string? clientCode,
                string? definitionId,
                string? checkCode,
                CaseService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.GetInFlightAsync(
                    new InFlightCaseQuery(clientCode, definitionId, checkCode), cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("GetInFlightCases");

        endpoints.MapGet("/internal/cases/counts", async (
                string clientCode,
                CaseService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.GetClientCaseCountsAsync(clientCode, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("GetClientCaseCounts");

        endpoints.MapPost("/internal/cases/clients/{clientCode}/deactivate", async (
                string clientCode,
                DeactivateClientCasesRequest? request,
                CaseService service,
                CancellationToken cancellationToken) =>
                (await service.DeactivateClientAsync(clientCode, request?.Reason, cancellationToken))
                    .Match(
                        value => Results.Ok(value),
                        error => Results.Problem(
                            detail: error.Message,
                            statusCode: ErrorCodes.ToStatusCode(error.Code),
                            extensions: new Dictionary<string, object?> { ["code"] = error.Code })))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("DeactivateClientCases");

        // Machine-to-machine, the other way round again: OptimumCore reads one applicant's cases for the
        // applicant dashboard and for the profile lock that refuses an edit while a case is in flight.
        endpoints.MapGet("/internal/cases/by-applicant/{applicantId}", async (
                string applicantId,
                CaseService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.GetForApplicantAsync(applicantId, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("GetApplicantCases");

        // Machine-to-machine: the cases one corporate submitted through the portal (roadmap item 19, slice 5).
        // OptimumCore reads it for the corporate dashboard and the IMS corporate Applications tab.
        endpoints.MapGet("/internal/cases/by-corporate/{corporateId:guid}", async (
                Guid corporateId,
                CaseService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.GetForCorporateAsync(corporateId, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("GetCorporateCases");

        // Machine-to-machine corporate case view: one case by reference, only while the corporate submitted
        // it. A reference the corporate did not submit answers 404, never 403.
        endpoints.MapGet("/internal/cases/by-corporate/{corporateId:guid}/by-reference/{referenceNumber}", async (
                Guid corporateId,
                string referenceNumber,
                CaseService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.GetByReferenceAsync(referenceNumber, cancellationToken);

                return result.IsSuccess
                       && result.Value.SubmittedByCorporateId == corporateId
                    ? Results.Ok(result.Value)
                    : Results.Problem(
                        detail: $"Case '{referenceNumber}' does not exist.",
                        statusCode: StatusCodes.Status404NotFound,
                        extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.NotFound });
            })
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("GetCorporateCaseByReference");

        // The applicant portal's own case list. The applicant id comes from the token, never from the query.
        endpoints.MapGet("/api/applicant/cases", async (
                ClaimsPrincipal principal,
                CaseService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.GetForApplicantAsync(ApplicantSubject(principal) ?? string.Empty, cancellationToken)))
            .RequireAuthorization(Policies.Applicant)
            .WithTags("Applicant")
            .WithName("ListApplicantCases");

        // Machine-to-machine intake: OptimumCore submits a validated, signed applicant application on the
        // applicant's behalf. Same service, same refusals, no applicant token needed on the wire.
        endpoints.MapPost("/internal/cases/intake", async (
                IntakeCaseRequest request,
                CaseService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.IntakeAsync(request, cancellationToken);

                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : result.Error!.ToApiResult();
            })
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("InternalIntakeCase");

        // Machine-to-machine case view: the applicant portal asks for one case by reference and the
        // applicant it must belong to. Another applicant's reference answers 404, never 403.
        endpoints.MapGet("/internal/cases/by-applicant/{applicantId}/by-reference/{referenceNumber}", async (
                string applicantId,
                string referenceNumber,
                CaseService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.GetByReferenceAsync(referenceNumber, cancellationToken);

                return result.IsSuccess
                       && string.Equals(result.Value.ApplicantId, applicantId, StringComparison.Ordinal)
                    ? Results.Ok(result.Value)
                    : Results.Problem(
                        detail: $"Case '{referenceNumber}' does not exist.",
                        statusCode: StatusCodes.Status404NotFound,
                        extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.NotFound });
            })
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("InternalGetApplicantCase");

        return endpoints;
    }

    private static Task<IResult> SubmitAsync(
        ClaimsPrincipal principal,
        SubmitCaseRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.SubmitAsync(WithTokenApplicant(request, principal), cancellationToken)
            .ToApiResultAsync(StatusCodes.Status201Created);

    private static Task<IResult> IntakeAsync(
        ClaimsPrincipal principal,
        IntakeCaseRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.IntakeAsync(WithTokenApplicant(request, principal), cancellationToken)
            .ToApiResultAsync(StatusCodes.Status201Created);

    /// <summary>
    /// An applicant token names the applicant; the body is not trusted to. A staff caller (admin) keeps the id
    /// the body carries, because staff submit on the applicant's behalf.
    /// </summary>
    private static SubmitCaseRequest WithTokenApplicant(SubmitCaseRequest request, ClaimsPrincipal principal) =>
        principal.IsInRole(Roles.Applicant) && ApplicantSubject(principal) is { } subject
            ? request with { ApplicantId = subject }
            : request;

    private static IntakeCaseRequest WithTokenApplicant(IntakeCaseRequest request, ClaimsPrincipal principal) =>
        principal.IsInRole(Roles.Applicant) && ApplicantSubject(principal) is { } subject
            ? request with { ApplicantId = subject }
            : request;

    private static string? ApplicantSubject(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(OptimaFyClaims.Subject)?.Value, out var subject)
            ? subject.ToString()
            : null;

    private static async Task<IResult> GetAsync(
        Guid caseId,
        CaseService service,
        CaseAccessScope scope,
        CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(caseId, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToApiResult();
        }

        var access = await scope.ResolveAsync(cancellationToken);

        // 404, not 403: a key account manager must not learn that a case outside its clients exists.
        return access.Allows(result.Value.CustomerId)
            ? result.ToApiResult()
            : Result<CaseResponse>.Fail(ErrorCodes.NotFound, $"Case {caseId} does not exist.").ToApiResult();
    }

    private static async Task<IResult> GetByReferenceAsync(
        string reference,
        CaseService service,
        CaseAccessScope scope,
        CancellationToken cancellationToken)
    {
        var result = await service.GetByReferenceAsync(reference, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToApiResult();
        }

        var access = await scope.ResolveAsync(cancellationToken);

        return access.Allows(result.Value.CustomerId)
            ? result.ToApiResult()
            : Result<CaseResponse>.Fail(
                ErrorCodes.NotFound, $"Case '{reference}' does not exist.").ToApiResult();
    }

    private static async Task<IResult> ListAsync(
        CaseService service,
        CaseAccessScope scope,
        CancellationToken cancellationToken,
        [FromQuery] CaseStage? stage = null,
        [FromQuery] string? ownerAgentId = null,
        [FromQuery] string? applicantId = null,
        [FromQuery] bool? open = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25)
    {
        var access = await scope.ResolveAsync(cancellationToken);

        var result = await service.ListAsync(
            new CaseQuery(
                stage, ownerAgentId, applicantId, open, page, pageSize,
                access.IsRestricted ? access.ClientCodes : null),
            cancellationToken);

        return Results.Ok(result);
    }

    private static Task<IResult> AssignAsync(
        Guid caseId,
        AssignCaseRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.AssignAsync(caseId, request.AgentId, cancellationToken).ToApiResultAsync();

    private static Task<IResult> ActivateAsync(
        Guid caseId,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.TransitionAsync(caseId, CaseTransitionTrigger.Activate, null, cancellationToken: cancellationToken)
            .ToApiResultAsync();

    private static Task<IResult> TransitionAsync(
        Guid caseId,
        CaseTransitionTrigger trigger,
        TransitionRequest? request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.TransitionAsync(caseId, trigger, request?.Reason, cancellationToken: cancellationToken)
            .ToApiResultAsync();

    private static Task<IResult> RecordCheckResultAsync(
        Guid caseId,
        string checkCode,
        RecordCheckResultRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.RecordCheckResultAsync(caseId, checkCode, request.Result, cancellationToken).ToApiResultAsync();

    /// <summary>Legacy alias: the three-value spoke is mapped onto its check code before dispatch.</summary>
    private static Task<IResult> RecordLegacySpokeResultAsync(
        Guid caseId,
        SpokeType spoke,
        RecordCheckResultRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.RecordCheckResultAsync(
                caseId, CheckFamily.FromSpokeType(spoke).ToUpperInvariant(), request.Result, cancellationToken)
            .ToApiResultAsync();
}

public sealed record RecordCheckResultRequest(CheckResult Result);
