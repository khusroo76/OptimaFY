using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.SpokeEngine.Application;

namespace OptimaFY.SpokeEngine.Endpoints;

public sealed record MlrGapRequest(string Reason);

public sealed record CompleteCheckRequest(CheckResult Result);

public static class SpokeEndpoints
{
    public static IEndpointRouteBuilder MapSpokeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/spokes").WithTags("Spoke checks");

        group.MapGet("/case/{caseId:guid}", async (
                Guid caseId,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListAsync(caseId, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/{caseId:guid}/{spoke}/mlr-gap", (
                Guid caseId,
                SpokeType spoke,
                MlrGapRequest request,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.RecordMlrGapAsync(caseId, spoke, request.Reason, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/{spoke}/mlr-met", (
                Guid caseId,
                SpokeType spoke,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.RecordMlrMetAsync(caseId, spoke, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/{spoke}/corrections", (
                Guid caseId,
                SpokeType spoke,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.ApplyCorrectionsAsync(caseId, spoke, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/{spoke}/verify", (
                Guid caseId,
                SpokeType spoke,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.VerifyAsync(caseId, spoke, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{caseId:guid}/{spoke}/complete", (
                Guid caseId,
                SpokeType spoke,
                CompleteCheckRequest request,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.CompleteAsync(caseId, spoke, request.Result, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        return endpoints;
    }
}
