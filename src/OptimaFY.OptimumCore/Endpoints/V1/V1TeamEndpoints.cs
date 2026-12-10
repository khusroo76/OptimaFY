using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The v1 team surface: which teams exist inside an office, who is in each one, and the hierarchy role
/// each member holds there. Membership is replace-all (<c>PUT</c>), because a caller states the set the
/// person works in rather than poking one edge at a time.
/// </summary>
public static class V1TeamEndpoints
{
    public static IEndpointRouteBuilder MapV1TeamEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var teams = endpoints.MapGroup("/api/v1/core/teams").WithTags("Teams (v1)");

        teams.MapGet("/", async (
                Guid? unitId,
                Guid? departmentId,
                string? search,
                bool? includeInactive,
                TeamAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(unitId, departmentId, search, includeInactive == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.TeamsRead)
            .WithName("V1ListTeams");

        // The catalogue the roster's role picker renders; never hard-code manager/team_lead/agent.
        teams.MapGet("/roles", (TeamAdmin admin) => V1Response.Ok(admin.RoleOptions()))
            .RequirePermission(Permissions.TeamsRead)
            .WithName("V1ListTeamRoles");

        teams.MapGet("/{teamId:guid}/members", async (
                Guid teamId,
                TeamAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.MembersAsync(teamId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.TeamsRead)
            .WithName("V1ListTeamMembers");

        // H14: 1..N teams per person, each with its own hierarchy role and reporting line.
        endpoints.MapPut("/api/v1/core/users/{userId:guid}/teams", async (
                Guid userId,
                SetTeamsRequest request,
                TeamAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetTeamsAsync(userId, request.Teams, cancellationToken)).Match(
                    value => V1Response.Ok(value, "Teams updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.TeamsWrite)
            .WithTags("Users (v1)")
            .WithName("V1SetUserTeams");

        endpoints.MapGet("/api/v1/core/users/{userId:guid}/teams", async (
                Guid userId,
                TeamAdmin admin,
                CancellationToken cancellationToken) =>
                V1Response.Ok(await admin.TeamsOfAsync(userId, cancellationToken)))
            .RequirePermission(Permissions.TeamsRead)
            .WithTags("Users (v1)")
            .WithName("V1GetUserTeams");

        return endpoints;
    }
}
