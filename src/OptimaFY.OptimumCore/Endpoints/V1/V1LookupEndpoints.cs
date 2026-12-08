using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Lookups;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The reference data (decision 11): the country and currency masters the client form, the package price
/// list and the dashboards all read. Reading is <c>lookups.read</c>; maintaining the masters is
/// <c>lookups.write</c>, which only an administrator holds - a client's author must point at a currency,
/// never invent one.
/// </summary>
public static class V1LookupEndpoints
{
    public static IEndpointRouteBuilder MapV1LookupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapCountries(endpoints);
        MapCurrencies(endpoints);

        return endpoints;
    }

    private static void MapCountries(IEndpointRouteBuilder endpoints)
    {
        var countries = endpoints.MapGroup("/api/v1/core/lookups/countries")
            .WithTags("Lookups (v1)");

        countries.MapGet("/", async (
                bool? includeInactive,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListCountriesAsync(includeInactive == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1ListCountries");

        countries.MapPost("/", async (
                CreateCountryRequest request,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.CreateCountryAsync(request, cancellationToken)).Match(
                    value => V1Response.Created(value, $"Country {value.Code} added."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1CreateCountry");

        countries.MapPut("/{code}", async (
                string code,
                UpdateCountryRequest request,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateCountryAsync(code, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"Country {value.Code} updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1UpdateCountry");

        countries.MapPatch("/{code}/active", async (
                string code,
                SetLookupActiveRequest request,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetCountryActiveAsync(code, request.IsActive, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value, value.IsActive ? $"Country {value.Code} activated." : $"Country {value.Code} deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1SetCountryActive");
    }

    private static void MapCurrencies(IEndpointRouteBuilder endpoints)
    {
        var currencies = endpoints.MapGroup("/api/v1/core/lookups/currencies")
            .WithTags("Lookups (v1)");

        currencies.MapGet("/", async (
                bool? includeInactive,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListCurrenciesAsync(includeInactive == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsRead)
            .WithName("V1ListCurrencies");

        currencies.MapPost("/", async (
                CreateCurrencyRequest request,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.CreateCurrencyAsync(request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value, $"Currency {value.Code} added with {value.DecimalPlaces} decimals."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1CreateCurrency");

        currencies.MapPut("/{code}", async (
                string code,
                UpdateCurrencyRequest request,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateCurrencyAsync(code, request, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value, $"Currency {value.Code} updated to {value.DecimalPlaces} decimals."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1UpdateCurrency");

        currencies.MapPatch("/{code}/active", async (
                string code,
                SetLookupActiveRequest request,
                LookupAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetCurrencyActiveAsync(code, request.IsActive, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value,
                        value.IsActive
                            ? $"Currency {value.Code} activated."
                            : $"Currency {value.Code} deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.LookupsWrite)
            .WithName("V1SetCurrencyActive");
    }
}
