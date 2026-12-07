using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The global design catalogues: workflow definitions and check definitions.
/// <para>
/// Both are append-only. A create makes a draft header, a publish appends an immutable version, and
/// there is deliberately no update or delete route: a version a client already adopted must never be
/// able to move underneath it.
/// </para>
/// </summary>
public static class V1DefinitionEndpoints
{
    public static IEndpointRouteBuilder MapV1DefinitionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapWorkflowDefinitions(endpoints);
        MapCheckDefinitions(endpoints);
        MapCheckPackages(endpoints);

        return endpoints;
    }

    private static void MapWorkflowDefinitions(IEndpointRouteBuilder endpoints)
    {
        var workflows = endpoints.MapGroup("/api/v1/core/workflow-definitions")
            .WithTags("Workflow definitions (v1)");

        workflows.MapGet("/", async (
                string? search,
                string? status,
                int? pageNumber,
                int? pageSize,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
            {
                var page = await catalogue.ListAsync(
                    search, status, V1Paging.Normalise(pageNumber, pageSize), cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.WorkflowsRead)
            .WithName("V1ListWorkflowDefinitions");

        workflows.MapPost("/", async (
                CreateWorkflowDefinitionRequest request,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.CreateAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Workflow definition '{created.DefinitionId}' created."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.WorkflowsWrite)
            .WithName("V1CreateWorkflowDefinition");

        workflows.MapGet("/{definitionId}", async (
                string definitionId,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.GetAsync(definitionId, cancellationToken)).Match(
                    definition => V1Response.Ok(definition),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.WorkflowsRead)
            .WithName("V1GetWorkflowDefinition");

        workflows.MapPost("/{definitionId}/versions", async (
                string definitionId,
                PublishWorkflowVersionRequest request,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.PublishAsync(definitionId, request, cancellationToken)).Match(
                    version => V1Response.Created(
                        version, $"Version {version.Version} published."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.WorkflowsWrite)
            .WithName("V1PublishWorkflowVersion");

        workflows.MapGet("/{definitionId}/versions/{version:int}", async (
                string definitionId,
                int version,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.GetVersionAsync(definitionId, version, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.WorkflowsRead)
            .WithName("V1GetWorkflowVersion");

        // Withdrawal, not deletion: the versions stay, the catalogue stops offering them. Refused while a
        // case is still in flight on the definition, which is why the route can answer 409.
        workflows.MapPost("/{definitionId}/retire", async (
                string definitionId,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.RetireAsync(definitionId, cancellationToken)).Match(
                    definition => V1Response.Ok(
                        definition, $"Workflow definition '{definition.DefinitionId}' retired."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.WorkflowsWrite)
            .WithName("V1RetireWorkflowDefinition");
    }

    private static void MapCheckDefinitions(IEndpointRouteBuilder endpoints)
    {
        var checks = endpoints.MapGroup("/api/v1/core/check-definitions")
            .WithTags("Check definitions (v1)");

        checks.MapGet("/", async (
                string? search,
                string? status,
                int? pageNumber,
                int? pageSize,
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
            {
                var page = await catalogue.ListAsync(
                    search, status, V1Paging.Normalise(pageNumber, pageSize), cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1ListCheckDefinitions");

        checks.MapPost("/", async (
                CreateCheckDefinitionRequest request,
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.CreateAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Check definition '{created.CheckCode}' created."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1CreateCheckDefinition");

        checks.MapGet("/{checkDefinitionId:guid}", async (
                Guid checkDefinitionId,
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.GetAsync(checkDefinitionId, cancellationToken)).Match(
                    check => V1Response.Ok(check),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1GetCheckDefinition");

        checks.MapPost("/{checkDefinitionId:guid}/versions", async (
                Guid checkDefinitionId,
                PublishCheckVersionRequest request,
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.PublishAsync(checkDefinitionId, request, cancellationToken)).Match(
                    version => V1Response.Created(
                        version, $"Version {version.Version} published."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1PublishCheckVersion");

        checks.MapGet("/{checkDefinitionId:guid}/versions/{version:int}", async (
                Guid checkDefinitionId,
                int version,
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.GetVersionAsync(checkDefinitionId, version, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1GetCheckVersion");

        // Withdrawal, not deletion. Refused with definition_in_use while a case is still in flight on it.
        checks.MapPost("/{checkDefinitionId:guid}/retire", async (
                Guid checkDefinitionId,
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.RetireAsync(checkDefinitionId, cancellationToken)).Match(
                    check => V1Response.Ok(
                        check, $"Check definition '{check.CheckCode}' retired."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RetireCheckDefinition");
    }

    /// <summary>
    /// The package catalogue. It is append-only for the same reason the check catalogue is: a client's copy
    /// froze a version, so a price change is a new version and an edit is impossible by construction.
    /// </summary>
    private static void MapCheckPackages(IEndpointRouteBuilder endpoints)
    {
        var packages = endpoints.MapGroup("/api/v1/core/check-packages")
            .WithTags("Check packages (v1)");

        packages.MapGet("/", async (
                string? search,
                string? status,
                int? pageNumber,
                int? pageSize,
                CheckPackageCatalog catalogue,
                CancellationToken cancellationToken) =>
            {
                var page = await catalogue.ListAsync(
                    search, status, V1Paging.Normalise(pageNumber, pageSize), cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1ListCheckPackages");

        packages.MapPost("/", async (
                CreateCheckPackageRequest request,
                CheckPackageCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.CreateAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(
                        created, $"Check package '{created.PackageCode}' created."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1CreateCheckPackage");

        packages.MapGet("/{packageId:guid}", async (
                Guid packageId,
                CheckPackageCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.GetAsync(packageId, cancellationToken)).Match(
                    package => V1Response.Ok(package),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1GetCheckPackage");

        packages.MapPost("/{packageId:guid}/versions", async (
                Guid packageId,
                PublishCheckPackageVersionRequest request,
                CheckPackageCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.PublishAsync(packageId, request, cancellationToken)).Match(
                    version => V1Response.Created(version, $"Version {version.Version} published."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1PublishCheckPackageVersion");

        packages.MapGet("/{packageId:guid}/versions/{version:int}", async (
                Guid packageId,
                int version,
                CheckPackageCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.GetVersionAsync(packageId, version, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksRead)
            .WithName("V1GetCheckPackageVersion");

        // Refused with check_package_in_use while a case is still running one of its checks.
        packages.MapPost("/{packageId:guid}/retire", async (
                Guid packageId,
                CheckPackageCatalog catalogue,
                CancellationToken cancellationToken) =>
                (await catalogue.RetireAsync(packageId, cancellationToken)).Match(
                    package => V1Response.Ok(
                        package, $"Check package '{package.PackageCode}' retired."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RetireCheckPackage");
    }
}
