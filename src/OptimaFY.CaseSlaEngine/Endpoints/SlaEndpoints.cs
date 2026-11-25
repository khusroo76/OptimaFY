using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.CaseSlaEngine.Application;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;

namespace OptimaFY.CaseSlaEngine.Endpoints;

public sealed record StartSlaRequest(string ReferenceNumber, SlaKind Kind);

public static class SlaEndpoints
{
    public static IEndpointRouteBuilder MapSlaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/sla").WithTags("SLA");

        group.MapGet("/{caseId:guid}", async (
                Guid caseId,
                SlaService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListForCaseAsync(caseId, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/{caseId:guid}", (
                Guid caseId,
                StartSlaRequest request,
                SlaService service,
                CancellationToken cancellationToken) =>
                service.StartAsync(caseId, request.ReferenceNumber, request.Kind, cancellationToken)
                    .ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{caseId:guid}/pause/{kind}", (
                Guid caseId,
                SlaKind kind,
                SlaService service,
                CancellationToken cancellationToken) =>
                service.PauseAsync(caseId, kind, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{caseId:guid}/resume/{kind}", (
                Guid caseId,
                SlaKind kind,
                SlaService service,
                CancellationToken cancellationToken) =>
                service.ResumeAsync(caseId, kind, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{caseId:guid}/evaluate/{kind}", (
                Guid caseId,
                SlaKind kind,
                SlaService service,
                CancellationToken cancellationToken) =>
                service.EvaluateAsync(caseId, kind, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/{caseId:guid}/close", (
                Guid caseId,
                SlaService service,
                CancellationToken cancellationToken) =>
                service.CloseAsync(caseId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        return endpoints;
    }
}
