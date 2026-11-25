using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;
using OptimaFY.IntegrationEngine.Application;
using OptimaFY.IntegrationEngine.Clients;
using OptimaFY.IntegrationEngine.Endpoints;
using OptimaFY.IntegrationEngine.Messaging;
using OptimaFY.IntegrationEngine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY IntegrationEngine",
    "Hands validated case reports over to CSG and reconciles the acknowledgement webhook.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<IntegrationDbContext>(
    builder.Configuration.RequireConnectionString("IntegrationEngine"),
    typeof(IntegrationDbContext).Assembly.GetName().Name);

builder.Services.AddOptions<CsgOptions>().Bind(builder.Configuration.GetSection(CsgOptions.SectionName));

builder.Services.AddHttpClient<ICsgGateway, CsgGateway>((provider, client) =>
{
    var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<CsgOptions>>().Value;

    if (!string.IsNullOrWhiteSpace(options.BaseUrl))
    {
        client.BaseAddress = new Uri(options.BaseUrl, UriKind.Absolute);
    }

    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddScoped<HandoverService>();

builder.Services.AddOptimaFyConsumer<IntegrationCommandConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapIntegrationEndpoints();

app.Run();
