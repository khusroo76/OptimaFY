using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Endpoints;
using OptimaFY.CaseEngine.Messaging;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.CaseEngine.Workflows;
using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Web;
using OptimaFY.Core.Workflows;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptimaFyApi(
    "OptimaFY CaseEngine",
    "Owns the case aggregate: submission, assignment, the BRD §4 state machine, spoke projection and closure.");

builder.Services.AddOptimaFyCore(builder.Configuration);

builder.Services.AddOptimaFyDatabase<CaseDbContext>(
    builder.Configuration.RequireConnectionString("CaseEngine"),
    typeof(CaseDbContext).Assembly.GetName().Name);

builder.Services.AddOptions<AssignmentOptions>()
    .Bind(builder.Configuration.GetSection(AssignmentOptions.SectionName));

// OptimumCore owns the roster; a typed client keeps the auto-assignment rule in the owning service.
builder.Services.AddOptions<OptimumCoreOptions>()
    .Bind(builder.Configuration.GetSection(OptimumCoreOptions.SectionName));

builder.Services.AddHttpClient<IAgentDirectoryClient, AgentDirectoryClient>(client =>
    client.Timeout = TimeSpan.FromSeconds(10));

// The KAM's client list lives in OptimumCore's client master; CaseEngine reads it per request and
// fails closed, so an unreachable directory shows an account manager nothing rather than everything.
builder.Services.AddHttpClient<IKamClientDirectory, KamClientDirectory>(client =>
    client.Timeout = TimeSpan.FromSeconds(5));

// What a client is configured with is read at the moment a case starts, so the case can be pinned to
// the versions that were live then. A case that names an unknown, inactive or incomplete client is
// refused instead of being dispatched against a configuration nobody agreed to.
builder.Services.AddHttpClient<IClientConfigurationSource, ClientConfigurationClient>(client =>
    client.Timeout = TimeSpan.FromSeconds(5));

// The intake resolve: the one call the 1..N pipeline makes into OptimumCore. It brings the frozen schemas
// back with it, so CaseEngine validates an intake without a second round trip (D2).
builder.Services.AddHttpClient<IIntakeResolver, IntakeResolverClient>(client =>
    client.Timeout = TimeSpan.FromSeconds(10));

builder.Services.AddScoped<CaseAccessScope>();
builder.Services.AddScoped<CaseService>();

// Which definition a client runs is a business fact, so it stays in this database; the definitions
// themselves live in OptimaWF_DB under the client's Elsa tenant.
builder.Services.AddScoped<IWorkflowBindingStore, WorkflowBindingStore>();

// Elsa is optional: Workflows:Enabled=false registers the no-op orchestrator instead.
builder.Services.AddOptimaFyWorkflows(builder.Configuration);

builder.Services.AddOptimaFyConsumer<SpokeEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.UseOptimaFyWorkflows();
app.MapCaseEndpoints();

app.Run();
