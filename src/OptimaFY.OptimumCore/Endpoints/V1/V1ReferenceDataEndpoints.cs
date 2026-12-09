using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Lookups;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The reference and master data module: the sets the administrator maintains, and the currency-rate history those
/// prices are quoted against. Reading is <c>lookups.read</c> - a client form needs the document types as much as it
/// needs the countries - and every write is <c>lookups.write</c>, which only an administrator holds.
/// <para>
/// The legacy <c>/lookups/countries</c> and <c>/lookups/currencies</c> routes stay: they are what the client form and
/// the price list already call, and this module is the same table behind a wider door. Replacing them would be a
/// frontend change disguised as a backend one.
/// </para>
/// </summary>
public static class V1ReferenceDataEndpoints
{
    public static IEndpointRouteBuilder MapV1ReferenceDataEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapSets(endpoints);
        MapItems(endpoints);
        MapRates(endpoints);

        return endpoints;
    }

    private static void MapSets(IEndpointRouteBuilder endpoints)
    {
        var sets = endpoints.MapGroup("/api/v1/core/reference-data")
            .WithTags("Reference data (v1)");

        sets.MapGet("/", async (
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListSetsAsync(cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1ListReferenceDataSets");
    }

    private static void MapItems(IEndpointRouteBuilder endpoints)
    {
        var items = endpoints.MapGroup("/api/v1/core/reference-data/{set}")
            .WithTags("Reference data (v1)");

        items.MapGet("/", async (
                string set,
                bool? includeInactive,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListItemsAsync(set, includeInactive == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1ListReferenceDataItems");

        items.MapGet("/{code}", async (
                string set,
                string code,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.GetItemAsync(set, code, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1GetReferenceDataItem");

        items.MapPost("/", async (
                string set,
                CreateReferenceDataItemRequest request,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.CreateItemAsync(set, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value, $"{value.SetCode} item {value.Code} added."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1CreateReferenceDataItem");

        items.MapPut("/{code}", async (
                string set,
                string code,
                UpdateReferenceDataItemRequest request,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateItemAsync(set, code, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"{value.SetCode} item {value.Code} updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1UpdateReferenceDataItem");

        items.MapPatch("/{code}/active", async (
                string set,
                string code,
                SetLookupActiveRequest request,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetActiveAsync(set, code, request.IsActive, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value,
                        value.IsActive
                            ? $"{value.SetCode} item {value.Code} activated."
                            : $"{value.SetCode} item {value.Code} deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1SetReferenceDataItemActive");

        items.MapDelete("/{code}", async (
                string set,
                string code,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.DeleteAsync(set, code, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"{value.SetCode} item {value.Code} deleted."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1DeleteReferenceDataItem");

        items.MapGet("/{code}/usage", async (
                string set,
                string code,
                ReferenceDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListUsageAsync(set, code, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1ListReferenceDataUsage");
    }

    private static void MapRates(IEndpointRouteBuilder endpoints)
    {
        var rates = endpoints.MapGroup("/api/v1/core/reference-data/currencies")
            .WithTags("Reference data (v1)");

        rates.MapGet("/rates", async (
                string? currencyCode,
                string? baseCurrencyCode,
                CurrencyRateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(currencyCode, baseCurrencyCode, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1ListCurrencyRates");

        rates.MapPost("/{code}/rates", async (
                string code,
                RecordCurrencyRateRequest request,
                CurrencyRateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.RecordAsync(code, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value, $"{value.CurrencyCode} recorded at {value.Rate} {value.BaseCurrencyCode}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1RecordCurrencyRate");

        rates.MapGet("/{code}/rates/as-of", async (
                string code,
                string? baseCurrencyCode,
                DateTimeOffset? asOf,
                CurrencyRateAdmin admin,
                ISystemClock clock,
                CancellationToken cancellationToken) =>
                (await admin.FindAsOfAsync(
                    code, baseCurrencyCode, asOf ?? clock.UtcNow, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1GetCurrencyRateAsOf");
    }
}
