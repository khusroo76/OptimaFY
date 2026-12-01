using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// v1 read of the audit trail. Paged in the v1 shape so the console's table component parses one
/// pagination object across all of its lists.
/// </summary>
public static class V1AuditEndpoints
{
    public static IEndpointRouteBuilder MapV1AuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var audit = endpoints.MapGroup("/api/v1/core/audit").WithTags("User audit (v1)");

        audit.MapGet("/", async (
                string? entityType,
                Guid? entityId,
                string? action,
                int? pageNumber,
                int? pageSize,
                UserAuditLog log,
                CancellationToken cancellationToken) =>
            {
                var page = await log.ListAsync(
                    entityType,
                    entityId,
                    action,
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.AuditRead)
            .WithName("V1ListAudit");

        return endpoints;
    }
}
