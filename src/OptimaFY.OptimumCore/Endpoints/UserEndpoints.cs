using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// The user management surface introduced with Phase 1: paged reads, register/update, deactivation
/// and membership. Authorization is on permissions, not role slugs, so widening a role in the
/// catalogue is enough to grant the access. The legacy <c>/api/agents</c> routes stay for callers
/// that predate this module.
/// </summary>
public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup("/api/core/users").WithTags("Users");

        users.MapPost("/", (
                RegisterUserRequest request,
                UserAdmin admin,
                CancellationToken cancellationToken) =>
                admin.RegisterAsync(request, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequirePermission(Permissions.UsersWrite)
            .WithName("RegisterUser");

        users.MapGet("/", async (
                string? search,
                string? role,
                Guid? orgUnitId,
                bool? includeInactive,
                int? page,
                int? pageSize,
                UserAdmin admin,
                CancellationToken cancellationToken) =>
                Results.Ok(await admin.ListAsync(
                    search,
                    role,
                    orgUnitId,
                    includeInactive == true,
                    PageRequest.Normalise(page, pageSize),
                    cancellationToken)))
            .RequirePermission(Permissions.UsersRead)
            .WithName("ListUsers");

        users.MapGet("/{userId:guid}", (
                Guid userId,
                UserAdmin admin,
                CancellationToken cancellationToken) =>
                admin.GetAsync(userId, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.UsersRead)
            .WithName("GetUser");

        users.MapPost("/{userId:guid}/deactivate", (
                Guid userId,
                UserAdmin admin,
                CancellationToken cancellationToken) =>
                admin.DeactivateAsync(userId, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.UsersDeactivate)
            .WithName("DeactivateUser");

        users.MapPut("/{userId:guid}/org-unit", (
                Guid userId,
                AssignOrgUnitRequest request,
                UserAdmin admin,
                CancellationToken cancellationToken) =>
                admin.AssignOrgUnitAsync(userId, request.OrgUnitId, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.UsersWrite)
            .WithName("AssignUserOrgUnit");

        users.MapPut("/{userId:guid}/password", (
                Guid userId,
                SetPasswordRequest request,
                UserAdmin admin,
                CancellationToken cancellationToken) =>
                admin.ResetPasswordAsync(userId, request, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.UsersWrite)
            .WithName("SetUserPassword");

        return endpoints;
    }
}
