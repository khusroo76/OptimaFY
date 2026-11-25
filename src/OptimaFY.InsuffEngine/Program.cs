using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;
using OptimaFY.InsuffEngine.Application;
using OptimaFY.InsuffEngine.Endpoints;
using OptimaFY.InsuffEngine.Messaging;
using OptimaFY.InsuffEngine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY InsuffEngine",
    "Owns the eight insufficiency statuses, the seven-attempt plan and the 21 working day window.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<InsuffDbContext>(
    builder.Configuration.RequireConnectionString("InsuffEngine"),
    typeof(InsuffDbContext).Assembly.GetName().Name);

builder.Services.AddScoped<InsufficiencyService>();

builder.Services.AddOptimaFyConsumer<CaseEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapInsuffEndpoints();

app.Run();
