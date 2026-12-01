using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// v1 read of the role catalogue and of the permission vocabulary. Roles are data, so the same
/// <see cref="RoleCatalogService"/> that backs v0 answers here; only the envelope is v1.
/// </summary>
public static class V1RoleEndpoints
{
    public static IEndpointRouteBuilder MapV1RoleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var roles = endpoints.MapGroup("/api/v1/core/roles").WithTags("Roles (v1)");

        roles.MapGet("/", async (RoleCatalogService catalog, CancellationToken cancellationToken) =>
                V1Response.Ok(await catalog.ListAsync(cancellationToken)))
            .RequirePermission(Permissions.RolesRead)
            .WithName("V1ListRoles");

        roles.MapPut("/{code}", async (
                string code,
                UpsertRoleRequest request,
                RoleCatalogService catalog,
                CancellationToken cancellationToken) =>
                (await catalog.UpsertAsync(code, request, cancellationToken)).Match(
                    role => V1Response.Ok(role, $"Role '{role.Code}' updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.RolesWrite)
            .WithName("V1UpsertRole");

        var permissions = endpoints.MapGroup("/api/v1/core/permissions").WithTags("Roles (v1)");

        permissions.MapGet("/", async (RoleCatalogService catalog, CancellationToken cancellationToken) =>
                V1Response.Ok(await catalog.ListPermissionsAsync(cancellationToken)))
            .RequirePermission(Permissions.RolesRead)
            .WithName("V1ListPermissions");

        return endpoints;
    }
}
