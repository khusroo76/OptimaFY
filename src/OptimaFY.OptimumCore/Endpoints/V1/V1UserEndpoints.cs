using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The v1 roster: read, create, edit, re-role, activate/deactivate, reset a password, move a unit. Same
/// permissions as the v0 surface (<c>users.read</c>/<c>users.write</c>/<c>users.deactivate</c>), so a
/// deployment does not have to grant anything twice — only the envelope and the row shape differ.
/// </summary>
public static class V1UserEndpoints
{
    public static IEndpointRouteBuilder MapV1UserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup("/api/v1/core/users").WithTags("Users (v1)");

        users.MapGet("/", async (
                string? search,
                string? roleCode,
                Guid? orgUnitId,
                string? status,
                string? sortBy,
                string? sortDirection,
                int? pageNumber,
                int? pageSize,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
            {
                var page = await directory.ListAsync(new V1UserQuery(
                    search, roleCode, orgUnitId, status, sortBy, sortDirection, pageNumber, pageSize),
                    cancellationToken);

                return page.Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error));
            })
            .RequirePermission(Permissions.UsersRead)
            .WithName("V1ListUsers");

        users.MapPost("/", async (
                V1CreateUserRequest request,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.CreateAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"User {created.EmployeeCode} created."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersWrite)
            .WithName("V1CreateUser");

        users.MapGet("/{userId:guid}", async (
                Guid userId,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.GetAsync(userId, cancellationToken)).Match(
                    user => V1Response.Ok(user),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersRead)
            .WithName("V1GetUser");

        users.MapPut("/{userId:guid}", async (
                Guid userId,
                V1UpdateUserRequest request,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.UpdateAsync(userId, request, cancellationToken)).Match(
                    user => V1Response.Ok(user, "User updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersWrite)
            .WithName("V1UpdateUser");

        users.MapPut("/{userId:guid}/roles", async (
                Guid userId,
                V1SetRolesRequest request,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.SetRolesAsync(userId, request, cancellationToken)).Match(
                    user => V1Response.Ok(user, "Roles replaced."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersWrite)
            .WithName("V1SetUserRoles");

        users.MapPatch("/{userId:guid}/activate", async (
                Guid userId,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.SetActiveAsync(userId, active: true, cancellationToken)).Match(
                    user => V1Response.Ok(user, "User activated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersDeactivate)
            .WithName("V1ActivateUser");

        users.MapPatch("/{userId:guid}/deactivate", async (
                Guid userId,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.SetActiveAsync(userId, active: false, cancellationToken)).Match(
                    user => V1Response.Ok(user, "User deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersDeactivate)
            .WithName("V1DeactivateUser");

        users.MapPut("/{userId:guid}/password", async (
                Guid userId,
                SetPasswordRequest request,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.ResetPasswordAsync(userId, request.NewPassword, cancellationToken)).Match(
                    user => V1Response.Ok(user, "Password set."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersWrite)
            .WithName("V1SetUserPassword");

        users.MapPut("/{userId:guid}/org-unit", async (
                Guid userId,
                AssignOrgUnitRequest request,
                UserDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.AssignOrgUnitAsync(userId, request.OrgUnitId, cancellationToken)).Match(
                    user => V1Response.Ok(user, "Organisation unit assigned."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.UsersWrite)
            .WithName("V1AssignUserOrgUnit");

        return endpoints;
    }
}
