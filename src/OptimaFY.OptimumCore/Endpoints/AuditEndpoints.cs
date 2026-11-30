using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>Read-only view of the audit trail written by the user, role and organisation modules.</summary>
public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var audit = endpoints.MapGroup("/api/core/audit").WithTags("User audit");

        audit.MapGet("/", async (
                string? entityType,
                Guid? entityId,
                string? action,
                int? page,
                int? pageSize,
                UserAuditLog log,
                CancellationToken cancellationToken) =>
                Results.Ok(await log.ListAsync(
                    entityType,
                    entityId,
                    action,
                    PageRequest.Normalise(page, pageSize),
                    cancellationToken)))
            .RequirePermission(Permissions.AuditRead)
            .WithName("ListUserAudit");

        return endpoints;
    }
}
