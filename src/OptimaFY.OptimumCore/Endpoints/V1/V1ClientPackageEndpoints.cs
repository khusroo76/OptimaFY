using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The packages a client sells on (D6) and the amounts it sells them for (decision 13).
/// <para>
/// A client may offer several packages; each code has one active version, and each version carries one
/// amount per currency. Adopting a catalogue package and authoring a client package are separate routes
/// because they are separate acts: one copies a standing offer, the other writes a new one.
/// </para>
/// </summary>
public static class V1ClientPackageEndpoints
{
    public static IEndpointRouteBuilder MapV1ClientPackageEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var packages = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/packages")
            .WithTags("Client packages (v1)");

        packages.MapGet("/", async (
                Guid clientId,
                ClientPackageAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClientPackages");

        // Copies one published catalogue package onto the client, adopting its member checks with it.
        packages.MapPost("/adopt", async (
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
            .RequirePermission(Permissions.PackagesWrite)
            .WithName("V1AdoptClientPackage");

        packages.MapPost("/", async (
                Guid clientId,
                AuthorClientPackageRequest request,
                ClientPackageAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AuthorAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value,
                        $"Package {value.PackageCode} authored at v{value.Version} in " +
                        $"{value.Prices.Count} currenc{(value.Prices.Count == 1 ? "y" : "ies")}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.PackagesWrite)
            .WithName("V1AuthorClientPackage");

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

        packages.MapPut("/{packageId:guid}", async (
                Guid clientId,
                Guid packageId,
                ReviseClientPackageRequest request,
                ClientPackageAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ReviseAsync(clientId, packageId, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"Package {value.PackageCode} revised to v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.PackagesWrite)
            .WithName("V1ReviseClientPackage");

        packages.MapDelete("/{packageId:guid}", async (
                Guid clientId,
                Guid packageId,
                ClientPackageAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var retired = await admin.RetireAsync(clientId, packageId, cancellationToken);

                return retired.IsSuccess
                    ? V1Response.Ok(new { packageId, status = "Retired" }, "Package retired.")
                    : V1Response.Fail(retired.Error!);
            })
            .RequirePermission(Permissions.PackagesWrite)
            .WithName("V1RetireClientPackage");

        packages.MapPut("/{packageId:guid}/prices/{currencyCode}", async (
                Guid clientId,
                Guid packageId,
                string currencyCode,
                SetClientPackagePriceRequest request,
                ClientPackageAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetPriceAsync(clientId, packageId, currencyCode, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"Price set in {currencyCode.ToUpperInvariant()}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.PricesWrite)
            .WithName("V1SetClientPackagePrice");

        packages.MapDelete("/{packageId:guid}/prices/{currencyCode}", async (
                Guid clientId,
                Guid packageId,
                string currencyCode,
                ClientPackageAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.RemovePriceAsync(clientId, packageId, currencyCode, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value, $"{currencyCode.ToUpperInvariant()} removed from the price list."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.PricesWrite)
            .WithName("V1RemoveClientPackagePrice");

        return endpoints;
    }
}
