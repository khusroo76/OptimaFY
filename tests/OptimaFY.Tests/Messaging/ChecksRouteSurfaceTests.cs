using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.SpokeEngine.Application;
using OptimaFY.SpokeEngine.Endpoints;
using Xunit;

namespace OptimaFY.Tests.Messaging;

/// <summary>
/// The API surface speaks <c>checks</c>: the canonical routes live under <c>/api/checks</c>, and every
/// pre-checks path (<c>/api/spokes/**</c>, including the legacy <c>/{spoke}</c> aliases) still answers.
/// </summary>
public sealed class ChecksRouteSurfaceTests
{
    private static string[] Routes()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddRouting();
        builder.Services.AddAuthorization();
        builder.Services.AddScoped<SpokeCheckService>(_ => null!);
        var app = builder.Build();

        app.MapSpokeEndpoints();

        return ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => "/" + (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/'))
            .ToArray();
    }

    [Fact]
    public void The_canonical_check_routes_are_mapped_under_checks_and_keep_the_spokes_aliases()
    {
        var routes = Routes();

        string[] canonical =
        [
            "/api/checks/case/{caseId:guid}",
            "/api/checks/{caseId:guid}/checks/{checkCode}/mlr-gap",
            "/api/checks/{caseId:guid}/checks/{checkCode}/mlr-met",
            "/api/checks/{caseId:guid}/checks/{checkCode}/corrections",
            "/api/checks/{caseId:guid}/checks/{checkCode}/verify",
            "/api/checks/{caseId:guid}/checks/{checkCode}/complete",
        ];

        foreach (var route in canonical)
        {
            Assert.Contains(route, routes);
            Assert.Contains(route.Replace("/api/checks/", "/api/spokes/", StringComparison.Ordinal), routes);
        }

        Assert.Contains("/api/spokes/{caseId:guid}/{spoke}/mlr-gap", routes);
        Assert.Contains("/api/spokes/{caseId:guid}/{spoke}/complete", routes);
    }
}
