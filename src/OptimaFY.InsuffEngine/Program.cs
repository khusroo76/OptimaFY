using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;
using OptimaFY.InsuffEngine.Application;
using OptimaFY.InsuffEngine.Endpoints;
using OptimaFY.InsuffEngine.Messaging;
using OptimaFY.InsuffEngine.Persistence;
using OptimaFY.InsuffEngine.Scheduling;
using OptimaFY.InsuffEngine.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY InsuffEngine",
    "Owns the eight insufficiency statuses, the seven-attempt plan and the per-customer response window.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<InsuffDbContext>(
    builder.Configuration.RequireConnectionString("InsuffEngine"),
    typeof(InsuffDbContext).Assembly.GetName().Name);

builder.Services.AddOptions<InsufficiencyOptions>()
    .Bind(builder.Configuration.GetSection(InsufficiencyOptions.SectionName));

// The customer's TAT agreement lives in OptimumCore; reading it here keeps this clock and the case clocks on
// the same numbers, which is the fix for "the same insufficiency is two different colours".
builder.Services.AddOptimaFyTatAgreements(builder.Configuration);

builder.Services.AddScoped<InsufficiencySlaProfileService>();
builder.Services.AddScoped<FollowUpNotificationDispatcher>();
builder.Services.AddSingleton<IFollowUpEvidenceStore, FollowUpEvidenceStore>();
builder.Services.AddScoped<InsufficiencyService>();

// The clock must keep running while nobody is looking: band changes, deadlines and due attempts.
builder.Services.AddHostedService<InsufficiencySweeper>();

builder.Services.AddOptimaFyConsumer<CaseEventsConsumer>(builder.Configuration);

// Provider outcomes (sent / abandoned) come back from the communication module and close the follow-up loop.
builder.Services.AddOptimaFyConsumer<NotificationEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapInsuffEndpoints();

app.Run();
