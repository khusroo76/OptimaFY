using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY Gateway",
    "Single entry point for the IMS portal and the agent workspace; routes to the owning service.");

// The gateway only validates the token so it can reject anonymous traffic early; each service
// re-authorizes (defence in depth) using the same Jwt section.
builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UseOptimaFyPipeline();

// Anonymous: lets the portal discover which service owns a path without holding a token.
app.MapGet("/gateway/routes", (IConfiguration configuration) =>
{
    var routes = configuration.GetSection("ReverseProxy:Routes").GetChildren()
        .Select(route => new
        {
            name = route.Key,
            path = route["Match:Path"],
            cluster = route["ClusterId"],
        })
        .ToArray();

    return Results.Ok(new { gateway = "OptimaFY", routes });
})
.WithTags("Gateway")
.AllowAnonymous();

app.MapReverseProxy();

app.Run();
