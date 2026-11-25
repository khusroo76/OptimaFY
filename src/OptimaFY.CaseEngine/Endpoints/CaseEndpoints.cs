using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Contracts;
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
            .RequireAuthorization(Policies.ValidationAgent)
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

        // Machine-to-machine: a spoke or the integration engine reporting a terminal result.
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

    private static Task<IResult> GetAsync(Guid caseId, CaseService service, CancellationToken cancellationToken) =>
        service.GetAsync(caseId, cancellationToken).ToApiResultAsync();

    private static Task<IResult> GetByReferenceAsync(
        string reference,
        CaseService service,
        CancellationToken cancellationToken) =>
        service.GetByReferenceAsync(reference, cancellationToken).ToApiResultAsync();

    private static async Task<IResult> ListAsync(
        CaseService service,
        CancellationToken cancellationToken,
        [FromQuery] CaseStage? stage = null,
        [FromQuery] string? ownerAgentId = null,
        [FromQuery] string? applicantId = null,
        [FromQuery] bool? open = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25)
    {
        var result = await service.ListAsync(
            new CaseQuery(stage, ownerAgentId, applicantId, open, page, pageSize),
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
