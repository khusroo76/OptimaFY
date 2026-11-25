using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.IdentityEngine.Application;
using OptimaFY.IdentityEngine.Endpoints;
using OptimaFY.IdentityEngine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY IdentityEngine",
    "Staff roster, applicant projection and access tokens for every OptimaFY service.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<IdentityDbContext>(
    builder.Configuration.RequireConnectionString("IdentityEngine"),
    typeof(IdentityDbContext).Assembly.GetName().Name);

builder.Services.AddOptions<JwtOptions>().Bind(builder.Configuration.GetSection(JwtOptions.SectionName));

builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<AgentDirectory>();

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapIdentityEndpoints();

app.Run();
