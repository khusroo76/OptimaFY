using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;
using OptimaFY.NotificationEngine.Application;
using OptimaFY.NotificationEngine.Channels;
using OptimaFY.NotificationEngine.Endpoints;
using OptimaFY.NotificationEngine.Messaging;
using OptimaFY.NotificationEngine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY NotificationEngine",
    "Sends applicant and agent notifications and records every dispatch with its provider id.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<NotificationDbContext>(
    builder.Configuration.RequireConnectionString("NotificationEngine"),
    typeof(NotificationDbContext).Assembly.GetName().Name);

builder.Services.AddScoped<NotificationService>();
builder.Services.AddSingleton<IEmailSender, LoggingEmailSender>();

builder.Services.AddOptimaFyConsumer<NotificationCommandConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapNotificationEndpoints();

app.Run();
