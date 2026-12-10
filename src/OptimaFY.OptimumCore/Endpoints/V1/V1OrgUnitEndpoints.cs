using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The v1 organisation surface: Organization -> Department -> Unit -> Team. One endpoint set serves the
/// tree screen, the department picker and the office calendar screen; <c>/departments</c> and
/// <c>/units</c> are aliases over the same service, filtered to one level, because a UI that filters by
/// level should not have to know the enum's names.
/// </summary>
public static class V1OrgUnitEndpoints
{
    public static IEndpointRouteBuilder MapV1OrgUnitEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var units = endpoints.MapGroup("/api/v1/core/org-units").WithTags("Organisation (v1)");

        units.MapGet("/", async (
                Guid? parentId,
                Guid? departmentId,
                string? level,
                string? search,
                bool? includeInactive,
                bool? paginate,
                int? pageNumber,
                int? pageSize,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
            {
                if (!TryParseLevel(level, out var parsedLevel))
                {
                    return V1Response.Fail(AppError.Validation(
                        "level", $"Unknown level '{level}'. Use Organization, Department, Unit or Team."));
                }

                // "The offices of this department" is the department's children, so departmentId is a
                // parent filter and the level defaults to Unit.
                var effectiveLevel = parsedLevel
                    ?? (departmentId is not null ? OrgUnitLevel.Unit : null);

                var window = await service.ListAsync(
                    parentId ?? departmentId,
                    effectiveLevel,
                    search,
                    includeInactive == true,
                    PageRequest.Normalise(pageNumber, pageSize),
                    cancellationToken);

                // The grid asks for a page; a picker asks for the whole list. One route serves both.
                return paginate == false
                    ? V1Response.Ok(window.Items)
                    : V1Response.Ok(window.ToV1Page());
            })
            .RequirePermission(Permissions.OrgRead)
            .WithName("V1ListOrgUnits");

        units.MapGet("/lookup", async (
                string? level,
                Guid? parentId,
                string? search,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
            {
                if (!TryParseLevel(level, out var parsed))
                {
                    return V1Response.Fail(AppError.Validation(
                        "level", $"Unknown level '{level}'. Use Organization, Department, Unit or Team."));
                }

                return (await service.LookupAsync(parsed, parentId, search, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error));
            })
            .RequirePermission(Permissions.OrgRead)
            .WithName("V1LookupOrgUnits");

        units.MapGet("/{unitId:guid}", async (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.GetAsync(unitId, cancellationToken)).Match(
                    unit => V1Response.Ok(unit),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.OrgRead)
            .WithName("V1GetOrgUnit");

        // A2: the unit screen's "who changed this office" panel, in the same round trip.
        units.MapGet("/{unitId:guid}/audit", async (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.GetWithAuditAsync(unitId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.AuditRead)
            .WithName("V1GetOrgUnitAudit");

        // InsertUpdate: `id` absent creates, `id` present updates. The master-data grid's save button.
        units.MapPost("/", async (
                SaveOrgUnitRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.SaveAsync(request, cancellationToken)).Match(
                    saved => V1Response.Created(saved, $"Organisation unit '{saved.Unit.Code}' saved."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.OrgWrite)
            .WithName("V1SaveOrgUnit");

        units.MapPut("/{unitId:guid}", async (
                Guid unitId,
                UpdateOrgUnitRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.UpdateAsync(unitId, request, cancellationToken)).Match(
                    unit => V1Response.Ok(unit, "Organisation unit updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.OrgWrite)
            .WithName("V1UpdateOrgUnit");

        // U1: the office calendar has its own grant, so a rota editor need not be able to move the tree.
        units.MapPut("/{unitId:guid}/calendar", async (
                Guid unitId,
                UnitCalendarRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
            {
                var current = await service.GetAsync(unitId, cancellationToken);

                if (current.IsFailure)
                {
                    return V1Response.Fail(current.Error!);
                }

                return (await service.UpdateAsync(
                    unitId,
                    new UpdateOrgUnitRequest(current.Value.Name, current.Value.LeaderAgentId, request),
                    cancellationToken)).Match(
                    unit => V1Response.Ok(unit, "Office calendar saved."),
                    error => V1Response.Fail(error));
            })
            .RequirePermission(Permissions.OrgCalendarWrite)
            .WithName("V1SetOrgUnitCalendar");

        units.MapPut("/{unitId:guid}/parent", async (
                Guid unitId,
                MoveOrgUnitRequest request,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.MoveAsync(unitId, request.ParentId, cancellationToken)).Match(
                    unit => V1Response.Ok(unit, "Organisation unit moved."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.OrgWrite)
            .WithName("V1MoveOrgUnit");

        units.MapPatch("/{unitId:guid}/activate", async (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.SetActiveAsync(unitId, active: true, cancellationToken)).Match(
                    unit => V1Response.Ok(unit, "Organisation unit activated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.OrgWrite)
            .WithName("V1ActivateOrgUnit");

        units.MapPatch("/{unitId:guid}/deactivate", async (
                Guid unitId,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                (await service.SetActiveAsync(unitId, active: false, cancellationToken)).Match(
                    unit => V1Response.Ok(unit, "Organisation unit deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.OrgWrite)
            .WithName("V1DeactivateOrgUnit");

        // -------------------------------------------------------------- departments and offices
        endpoints.MapGet("/api/v1/core/departments", async (
                string? search,
                bool? includeInactive,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
                V1Response.Ok((await service.ListAsync(
                    null,
                    OrgUnitLevel.Department,
                    search,
                    includeInactive == true,
                    new PageRequest(1, 200),
                    cancellationToken)).Items))
            .RequirePermission(Permissions.OrgRead)
            .WithTags("Organisation (v1)")
            .WithName("V1ListDepartments");

        // U3: the offices, optionally one department's, optionally one country's — the roster's seat picker.
        endpoints.MapGet("/api/v1/core/units", async (
                Guid? departmentId,
                string? countryCode,
                string? search,
                bool? includeInactive,
                OrgUnitService service,
                CancellationToken cancellationToken) =>
            {
                var page = await service.ListAsync(
                    departmentId,
                    OrgUnitLevel.Unit,
                    search,
                    includeInactive == true,
                    new PageRequest(1, 500),
                    cancellationToken);

                var items = string.IsNullOrWhiteSpace(countryCode)
                    ? page.Items
                    : page.Items.Where(unit => unit.CountryCode == countryCode.Trim().ToUpperInvariant()).ToArray();

                return V1Response.Ok(items);
            })
            .RequirePermission(Permissions.OrgRead)
            .WithTags("Organisation (v1)")
            .WithName("V1ListUnits");

        return endpoints;
    }

    private static bool TryParseLevel(string? level, out OrgUnitLevel? parsed)
    {
        parsed = null;

        if (string.IsNullOrWhiteSpace(level)
            || string.Equals(level.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!Enum.TryParse<OrgUnitLevel>(level.Trim(), ignoreCase: true, out var value))
        {
            return false;
        }

        parsed = value;

        return true;
    }
}
