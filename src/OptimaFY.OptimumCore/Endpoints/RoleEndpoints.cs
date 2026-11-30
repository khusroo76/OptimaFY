using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// The role catalogue: read the bundles, read the permission vocabulary, and replace a bundle.
/// Grants are data, so this is the endpoint a configuration administrator uses instead of a
/// deployment.
/// </summary>
public static class RoleEndpoints
{
    public static IEndpointRouteBuilder MapRoleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var roles = endpoints.MapGroup("/api/core/roles").WithTags("Roles");

        roles.MapGet("/", async (RoleCatalogService catalog, CancellationToken cancellationToken) =>
                Results.Ok(await catalog.ListAsync(cancellationToken)))
            .RequirePermission(Permissions.RolesRead)
            .WithName("ListRoles");

        roles.MapPut("/{code}", (
                string code,
                UpsertRoleRequest request,
                RoleCatalogService catalog,
                CancellationToken cancellationToken) =>
                catalog.UpsertAsync(code, request, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.RolesWrite)
            .WithName("UpsertRole");

        var permissions = endpoints.MapGroup("/api/core/permissions").WithTags("Roles");

        permissions.MapGet("/", async (RoleCatalogService catalog, CancellationToken cancellationToken) =>
                Results.Ok(await catalog.ListPermissionsAsync(cancellationToken)))
            .RequirePermission(Permissions.RolesRead)
            .WithName("ListPermissions");

        return endpoints;
    }
}
