using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;
using OptimaFY.SpokeEngine.Application;
using OptimaFY.SpokeEngine.Endpoints;
using OptimaFY.SpokeEngine.Messaging;
using OptimaFY.SpokeEngine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY SpokeEngine",
    "Runs the Education, Employment and Certification checks and publishes spoke events.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<SpokeDbContext>(
    builder.Configuration.RequireConnectionString("SpokeEngine"),
    typeof(SpokeDbContext).Assembly.GetName().Name);

builder.Services.AddScoped<SpokeCheckService>();
builder.Services.AddSingleton<IVerificationGateway, SimulatedVerificationGateway>();

builder.Services.AddOptimaFyConsumer<SpokeCommandConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapSpokeEndpoints();

app.Run();
