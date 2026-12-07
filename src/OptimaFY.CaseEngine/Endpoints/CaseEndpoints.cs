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

        // Machine-to-machine: a spoke reporting a terminal result.
        endpoints.MapPost("/internal/cases/{caseId:guid}/spokes/{spoke}/result", RecordSpokeResultAsync)
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("RecordSpokeResult");

        return endpoints;
    }

    private static Task<IResult> SubmitAsync(
        SubmitCaseRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.SubmitAsync(request, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created);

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

    private static Task<IResult> RecordSpokeResultAsync(
        Guid caseId,
        SpokeType spoke,
        RecordSpokeResultRequest request,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.RecordSpokeResultAsync(caseId, spoke, request.Result, cancellationToken).ToApiResultAsync();
}

public sealed record RecordSpokeResultRequest(CheckResult Result);
