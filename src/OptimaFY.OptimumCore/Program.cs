using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Endpoints;
using OptimaFY.OptimumCore.Messaging;
using OptimaFY.OptimumCore.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY OptimumCore",
    "User management, client and agreement configuration, check definitions and access tokens for every OptimaFY service.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<OptimumCoreDbContext>(
    builder.Configuration.RequireConnectionString("OptimumCore"),
    typeof(OptimumCoreDbContext).Assembly.GetName().Name);

builder.Services.AddOptions<JwtOptions>().Bind(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddOptions<AccessBootstrapOptions>()
    .Bind(builder.Configuration.GetSection(AccessBootstrapOptions.SectionName));

builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<AgentDirectory>();
builder.Services.AddScoped<UserAuditLog>();
builder.Services.AddScoped<RoleCatalogService>();
builder.Services.AddScoped<UserAdmin>();
builder.Services.AddScoped<OrgUnitService>();
builder.Services.AddScoped<CaseloadTracker>();
builder.Services.AddHostedService<AccessBootstrap>();

builder.Services.AddOptimaFyConsumer<CaseEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapOptimumCoreEndpoints();

app.Run();
