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

        return endpoints;
    }

    private static Task<IResult> SubmitAsync(
        SubmitCaseRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.SubmitAsync(request, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created);

    private static Task<IResult> IntakeAsync(
        IntakeCaseRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.IntakeAsync(request, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created);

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
