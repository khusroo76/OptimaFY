using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The client's own check definitions (authored checks): the second door onto a client's check list. Adoption
/// from the global catalogue stays at <c>PUT /clients/{id}/configuration/checks</c>, because that route moves a
/// catalogue copy; these routes write a check that has no catalogue row behind it.
/// <para>
/// Both are <c>checks.write</c> - an operator who may bind a check to a client may also write one for it - and
/// both land in the same frozen-copy table, so intake and case snapshots never learn the difference.
/// </para>
/// </summary>
public static class V1ClientCheckEndpoints
{
    public static IEndpointRouteBuilder MapV1ClientCheckEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var checks = endpoints.MapGroup("/api/v1/core/clients/{clientId}/check-definitions")
            .WithTags("Client checks (v1)");

        checks.MapGet("/", async (
                Guid clientId,
                bool? includeRetired,
                ClientCheckAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(clientId, includeRetired == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1ListClientChecks");

        checks.MapGet("/{checkCode}", async (
                Guid clientId,
                string checkCode,
                ClientCheckAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.GetAsync(clientId, checkCode, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1GetClientCheck");

        checks.MapGet("/{checkCode}/revisions", async (
                Guid clientId,
                string checkCode,
                ClientCheckAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListRevisionsAsync(clientId, checkCode, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1ListClientCheckRevisions");

        checks.MapPost("/", async (
                Guid clientId,
                AuthorClientCheckRequest request,
                ClientCheckAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AuthorAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value, $"Check {value.CheckCode} authored at v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1AuthorClientCheck");

        checks.MapPut("/{checkCode}", async (
                Guid clientId,
                string checkCode,
                AuthorClientCheckRequest request,
                ClientCheckAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ReviseAsync(clientId, checkCode, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"Check {value.CheckCode} revised to v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1ReviseClientCheck");

        checks.MapDelete("/{checkCode}", async (
                Guid clientId,
                string checkCode,
                ClientCheckAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var retired = await admin.RetireAsync(clientId, checkCode, cancellationToken);

                return retired.IsSuccess
                    ? V1Response.Ok(new { checkCode, status = "Retired" }, "Check retired.")
                    : V1Response.Fail(retired.Error!);
            })
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RetireAuthoredClientCheck");

        return endpoints;
    }
}
