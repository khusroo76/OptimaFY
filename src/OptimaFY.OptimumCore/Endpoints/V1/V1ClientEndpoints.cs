using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>Submitted check data: a flat map of field code to JSON value.</summary>
public sealed record SubmitCheckDataRequest(Dictionary<string, JsonElement>? Data);

/// <summary>
/// The client master, its configuration and the key account manager lookup - the module the SPA's
/// "Clients" section is built on.
/// <para>
/// Permissions are split so that one operator can bind a published workflow to a client
/// (<c>clients.caseflow</c>) without being able to publish a new workflow (<c>workflows.write</c>),
/// and so that moving a client between owners (<c>clients.kam</c>) is a separate grant from editing
/// its address.
/// </para>
/// </summary>
public static class V1ClientEndpoints
{
    public static IEndpointRouteBuilder MapV1ClientEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapClients(endpoints);
        MapKeyAccountManagers(endpoints);
        MapConfiguration(endpoints);
        MapPackages(endpoints);
        MapKeywords(endpoints);

        return endpoints;
    }

    private static void MapClients(IEndpointRouteBuilder endpoints)
    {
        var clients = endpoints.MapGroup("/api/v1/core/clients").WithTags("Clients (v1)");

        clients.MapGet("/", async (
                string? search,
                Guid? kamAgentId,
                string? status,
                int? pageNumber,
                int? pageSize,
                ClientDirectory directory,
                CancellationToken cancellationToken) =>
            {
                var page = await directory.ListAsync(
                    new ClientQuery(search, kamAgentId, status),
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClients");

        clients.MapPost("/", async (
                CreateClientRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.CreateAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Client {created.ClientCode} created."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1CreateClient");

        clients.MapGet("/{clientId:guid}", async (
                Guid clientId,
                ClientDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.GetAsync(clientId, cancellationToken)).Match(
                    client => V1Response.Ok(client),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClient");

        clients.MapPut("/{clientId:guid}", async (
                Guid clientId,
                UpdateClientRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateAsync(clientId, request, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1UpdateClient");

        clients.MapPatch("/{clientId:guid}/activate", async (
                Guid clientId,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetActiveAsync(clientId, active: true, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client activated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsDeactivate)
            .WithName("V1ActivateClient");

        clients.MapPatch("/{clientId:guid}/deactivate", async (
                Guid clientId,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetActiveAsync(clientId, active: false, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsDeactivate)
            .WithName("V1DeactivateClient");

        clients.MapPut("/{clientId:guid}/key-account-manager", async (
                Guid clientId,
                AssignKamRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AssignKamAsync(clientId, request.KamAgentId, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Key account manager assigned."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsKam)
            .WithName("V1AssignClientKam");
    }

    /// <summary>
    /// The lookup the client form populates its owner picker from. It is a separate permission
    /// (<c>clients.kam</c>) because it exposes the roster filtered by role.
    /// </summary>
    private static void MapKeyAccountManagers(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/core/key-account-managers", async (
                string? search,
                bool? includeInactive,
                int? pageNumber,
                int? pageSize,
                KamDirectory kams,
                CancellationToken cancellationToken) =>
            {
                var page = await kams.ListAsync(
                    search,
                    includeInactive == true,
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ClientsKam)
            .WithTags("Clients (v1)")
            .WithName("V1ListKeyAccountManagers");
    }

    /// <summary>
    /// What a client is configured with, plus the adopt/migrate lifecycle and the data-validation route.
    /// </summary>
    private static void MapConfiguration(IEndpointRouteBuilder endpoints)
    {
        var configuration = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}")
            .WithTags("Client configuration (v1)");

        configuration.MapGet("/configuration", async (
                Guid clientId,
                bool? includeHistory,
                ClientConfigurationReader reader,
                CancellationToken cancellationToken) =>
                (await reader.GetAsync(clientId, includeHistory == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClientConfiguration");

        configuration.MapPut("/caseflow", async (
                Guid clientId,
                AdoptCaseflowRequest request,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AdoptCaseflowAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value,
                        value.UpdateAvailable
                            ? $"Workflow bound at v{value.Version}; v{value.LatestVersion} is available."
                            : $"Workflow bound at v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsCaseflow)
            .WithName("V1AdoptClientCaseflow");

        configuration.MapPost("/checks", async (
                Guid clientId,
                AdoptCheckRequest request,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AdoptCheckAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value,
                        value.UpdateAvailable
                            ? $"Check {value.CheckCode} bound at v{value.Version}; v{value.LatestVersion} is available."
                            : $"Check {value.CheckCode} bound at v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1AdoptClientCheck");

        configuration.MapDelete("/checks/{checkCode}", async (
                Guid clientId,
                string checkCode,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var retired = await admin.RetireCheckAsync(clientId, checkCode, cancellationToken);

                return retired.IsSuccess
                    ? V1Response.Ok(new { checkCode, status = "Retired" }, "Check retired.")
                    : V1Response.Fail(retired.Error!);
            })
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RetireClientCheck");

        // Validates submitted data against this client's frozen copy of the check. It answers the
        // normalised values, so the caller stores exactly what was validated.
        configuration.MapPost("/checks/{checkCode}/validate", async (
                Guid clientId,
                string checkCode,
                SubmitCheckDataRequest request,
                ClientConfigurationReader reader,
                CancellationToken cancellationToken) =>
                (await reader.ValidateCheckAsync(clientId, checkCode, request.Data, cancellationToken)).Match(
                    value => V1Response.Ok(value, "Check data is valid."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1ValidateClientCheckData");
    }

    /// <summary>
    /// The package a client subscribes to (D6) and the quote that prices it (D4). Adopting a package also
    /// adopts its member checks - it is the one call that configures a client end to end.
    /// </summary>
    private static void MapPackages(IEndpointRouteBuilder endpoints)
    {
        var packages = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/packages")
            .WithTags("Client packages (v1)");

        packages.MapPost("/", async (
                Guid clientId,
                AdoptPackageRequest request,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AdoptPackageAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value,
                        value.UpdateAvailable
                            ? $"Package {value.PackageCode} bound at v{value.Version}; " +
                              $"v{value.LatestVersion} is available."
                            : $"Package {value.PackageCode} bound at v{value.Version} " +
                              $"({value.Price} {value.Currency}, {value.Checks.Count} checks)."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1AdoptClientPackage");

        packages.MapPost("/quote", async (
                Guid clientId,
                QuotePackageRequest? request,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.QuoteAsync(
                    clientId, request ?? new QuotePackageRequest(), cancellationToken)).Match(
                    value => V1Response.Ok(value, $"Quote total {value.Total} {value.Currency}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1QuoteClientPackage");

        packages.MapDelete("/", async (
                Guid clientId,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var retired = await admin.RetirePackageAsync(clientId, cancellationToken);

                return retired.IsSuccess
                    ? V1Response.Ok(new { clientId, status = "Retired" }, "Package retired.")
                    : V1Response.Fail(retired.Error!);
            })
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RetireClientPackage");
    }

    /// <summary>
    /// The client's check vocabulary (D5). Client-scoped by construction: the client id is in the path of
    /// every route, so a keyword can never be looked up without one.
    /// </summary>
    private static void MapKeywords(IEndpointRouteBuilder endpoints)
    {
        var keywords = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/check-keywords")
            .WithTags("Client check keywords (v1)");

        keywords.MapGet("/", async (
                Guid clientId,
                CheckKeywordAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClientCheckKeywords");

        keywords.MapPost("/", async (
                Guid clientId,
                AddCheckKeywordRequest request,
                CheckKeywordAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AddAsync(clientId, request, cancellationToken)).Match(
                    created => V1Response.Created(
                        created, $"Keyword '{created.Keyword}' maps to check '{created.CheckCode}'."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1AddClientCheckKeyword");

        keywords.MapDelete("/{keyword}", async (
                Guid clientId,
                string keyword,
                CheckKeywordAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var removed = await admin.RemoveAsync(clientId, keyword, cancellationToken);

                return removed.IsSuccess
                    ? V1Response.Ok(new { keyword, status = "Removed" }, "Keyword removed.")
                    : V1Response.Fail(removed.Error!);
            })
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RemoveClientCheckKeyword");
    }
}
