using OptimaFY.CaseSlaEngine.Application;
using OptimaFY.CaseSlaEngine.Endpoints;
using OptimaFY.CaseSlaEngine.Messaging;
using OptimaFY.CaseSlaEngine.Persistence;
using OptimaFY.CaseSlaEngine.Scheduling;
using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY CaseSlaEngine",
    "Working-time SLA clocks: validation bands in working hours, insufficiency TAT in working days.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<SlaDbContext>(
    builder.Configuration.RequireConnectionString("CaseSlaEngine"),
    typeof(SlaDbContext).Assembly.GetName().Name);

builder.Services.AddScoped<SlaService>();
builder.Services.AddHostedService<SlaSweeper>();

// The customer's TAT agreement is authored in OptimumCore and read here; an unreachable OptimumCore falls
// back to the house baseline rather than stopping every clock in the platform.
builder.Services.AddOptimaFyTatAgreements(builder.Configuration);

builder.Services.AddOptimaFyConsumer<CaseEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapSlaEndpoints();

app.Run();
