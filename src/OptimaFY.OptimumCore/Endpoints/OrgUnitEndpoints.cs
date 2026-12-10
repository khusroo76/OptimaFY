using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// The four-level organisation hierarchy: Organization -> Department -> Unit -> Team. There is
/// deliberately no delete route: units are deactivated and audited, never removed (H13).
/// </summary>
public static class OrgUnitEndpoints
{
    public static IEndpointRouteBuilder MapOrgUnitEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var units = endpoints.MapGroup("/api/core/org-units").WithTags("Organisation units");

        units.MapGet("/", async (
                Guid? parentId,
                string? level,
                string? search,
                bool? includeInactive,
                int? page,
                int? pageSize,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
            {
                if (!TryParseLevel(level, out var parsed))
                {
                    return AppError.Validation(
                        "level",
                        $"Unknown level '{level}'. Use Organization, Department, Unit or Team.").ToApiResult();
                }

                return Results.Ok(await service.ListAsync(
                    parentId,
                    parsed,
                    search,
                    includeInactive == true,
                    PageRequest.Normalise(page, pageSize),
                    cancellationToken));
            })
            .RequirePermission(Permissions.OrgRead)
            .WithName("ListOrgUnits");

        units.MapGet("/{unitId:guid}", (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                service.GetAsync(unitId, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.OrgRead)
            .WithName("GetOrgUnit");

        units.MapPost("/", (
                CreateOrgUnitRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                service.CreateAsync(request, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequirePermission(Permissions.OrgWrite)
            .WithName("CreateOrgUnit");

        units.MapPut("/{unitId:guid}", (
                Guid unitId,
                UpdateOrgUnitRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                service.UpdateAsync(unitId, request, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.OrgWrite)
            .WithName("UpdateOrgUnit");

        units.MapPost("/{unitId:guid}/move", (
                Guid unitId,
                MoveOrgUnitRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                service.MoveAsync(unitId, request.ParentId, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.OrgWrite)
            .WithName("MoveOrgUnit");

        units.MapPost("/{unitId:guid}/deactivate", (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                service.SetActiveAsync(unitId, false, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.OrgWrite)
            .WithName("DeactivateOrgUnit");

        units.MapPost("/{unitId:guid}/activate", (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                service.SetActiveAsync(unitId, true, cancellationToken).ToApiResultAsync())
            .RequirePermission(Permissions.OrgWrite)
            .WithName("ActivateOrgUnit");

        return endpoints;
    }

    private static bool TryParseLevel(string? raw, out OrgUnitLevel? level)
    {
        level = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        if (!Enum.TryParse<OrgUnitLevel>(raw, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
        {
            return false;
        }

        level = parsed;

        return true;
    }
}
