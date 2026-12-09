using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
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
builder.Services.AddOptions<AuthOptions>().Bind(builder.Configuration.GetSection(AuthOptions.SectionName));

builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<CredentialStore>();
builder.Services.AddScoped<OtpChallenges>();
builder.Services.AddScoped<PasswordSignIn>();
builder.Services.AddScoped<AgentDirectory>();
builder.Services.AddScoped<UserAuditLog>();
builder.Services.AddScoped<RoleCatalogService>();
builder.Services.AddScoped<UserAdmin>();
builder.Services.AddScoped<UserDirectory>();
builder.Services.AddScoped<OrgUnitService>();
builder.Services.AddScoped<CaseloadTracker>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientDirectory>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.KamDirectory>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationReader>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.CheckKeywordAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAuditLog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientTatAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientPackageAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientPersonalDataAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientReports>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.LookupAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.WorkflowDefinitionCatalog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.CheckDefinitionCatalog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.CheckPackageCatalog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Intake.IntakeResolver>();

// The guards that need case state (retire a definition, orphan a client, deactivate a client) read it
// from CaseEngine rather than keeping a projection that could be seconds stale.
builder.Services.AddOptions<OptimaFY.OptimumCore.Application.Clients.CaseEngineOptions>()
    .Bind(builder.Configuration.GetSection(OptimaFY.OptimumCore.Application.Clients.CaseEngineOptions.SectionName));

builder.Services.AddHttpClient<
        OptimaFY.OptimumCore.Application.Clients.IInFlightCaseGateway,
        OptimaFY.OptimumCore.Application.Clients.CaseEngineInFlightCases>(client =>
    client.Timeout = TimeSpan.FromSeconds(5));

builder.Services.AddHostedService<AccessBootstrap>();

// The country and currency masters ship with the platform: seeded idempotently so a fresh database can
// create a client on day one, and never overwritten, so an operator's edit survives a restart.
builder.Services.AddHostedService<OptimaFY.OptimumCore.Application.Lookups.LookupSeeder>();

builder.Services.AddOptimaFyConsumer<CaseEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapOptimumCoreEndpoints();

app.Run();
