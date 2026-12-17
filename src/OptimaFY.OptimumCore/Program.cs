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
builder.Services.AddScoped<AuthSessions>();
// The same instance the endpoints use: the shared JWT validation only needs the read side of it.
builder.Services.AddScoped<ITokenDenylist>(provider => provider.GetRequiredService<AuthSessions>());
builder.Services.AddScoped<PasswordSignIn>();
builder.Services.AddScoped<AgentDirectory>();
builder.Services.AddScoped<UserAuditLog>();
builder.Services.AddScoped<RoleCatalogService>();
builder.Services.AddScoped<UserAdmin>();
builder.Services.AddScoped<UserDirectory>();
builder.Services.AddScoped<OrgUnitService>();
builder.Services.AddScoped<TeamAdmin>();
builder.Services.AddScoped<CaseloadTracker>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientDirectory>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.KamDirectory>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientCheckAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationReader>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.CheckKeywordAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientReferenceCodeAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientCounters>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAuditLog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientTatAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientPackageAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientPersonalDataAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientReports>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.LookupAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataUsageLog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.CurrencyRateAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSource>();

// A check body borrows a dropdown's options from the reference data by set key. The interface is what the
// publish path depends on, so the resolution can be tested with a hand-written source and the module can
// swap the storage without touching the validator.
builder.Services.AddScoped<OptimaFY.Core.Validation.ICheckOptionSource>(provider =>
    provider.GetRequiredService<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSource>());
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

// The applicant portal's own window on CaseEngine: the dashboard's case list and the profile lock.
builder.Services.AddHttpClient<
        OptimaFY.OptimumCore.Application.Applicants.IApplicantCaseGateway,
        OptimaFY.OptimumCore.Application.Applicants.CaseEngineApplicantCases>(client =>
    client.Timeout = TimeSpan.FromSeconds(5));

// Applicant self-service: sign-up, the two-step sign-in, password change/reset, profile, documents.
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.IMrzReader,
    OptimaFY.OptimumCore.Application.Applicants.PassportMrzReader>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantDirectory>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantCredentials>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantNotifications>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantRegistration>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantProfiles>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantDocuments>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantPasswords>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantAuthentication>();

// Corporates (roadmap item 19): the PRO / business-partner portal and the IMS corporate surface.
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateCredentials>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateNotifications>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateProfiles>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateRegistration>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateAuthentication>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporatePasswords>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateDirectory>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateAdmin>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateMembers>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateGate>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateCases>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateBilling>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateInbox>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateFeedback>();

// The monthly invoice sweep (roadmap item 19, slice 11): bills the previous month for every Active
// monthly-invoice corporate on or after the configured day.
builder.Services.AddOptions<OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceOptions>()
    .Bind(builder.Configuration.GetSection(
        OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceOptions.SectionName));
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceSchedulerJob>();
builder.Services.AddHostedService<OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceSchedulerHostedService>();

// The corporate portal's window on CaseEngine: the cases one corporate submitted (roadmap item 19, slice 5).
builder.Services.AddHttpClient<
        OptimaFY.OptimumCore.Application.Corporates.ICorporateCaseGateway,
        OptimaFY.OptimumCore.Application.Corporates.CaseEngineCorporateCases>(client =>
    client.Timeout = TimeSpan.FromSeconds(5));

// Applicant case creation: package discovery, per-check documents with OCR, drafts, payment, submission,
// case view, activity log and the draft reminder sweep.
builder.Services.AddOptions<OptimaFY.OptimumCore.Application.Applicants.OcrOptions>()
    .Bind(builder.Configuration.GetSection(OptimaFY.OptimumCore.Application.Applicants.OcrOptions.SectionName));
builder.Services.AddOptions<OptimaFY.OptimumCore.Application.Applicants.PaymentOptions>()
    .Bind(builder.Configuration.GetSection(OptimaFY.OptimumCore.Application.Applicants.PaymentOptions.SectionName));
builder.Services.AddOptions<OptimaFY.OptimumCore.Application.Applicants.ApplicantDraftReminderOptions>()
    .Bind(builder.Configuration.GetSection(OptimaFY.OptimumCore.Application.Applicants.ApplicantDraftReminderOptions.SectionName));
builder.Services.AddOptions<OptimaFY.OptimumCore.Application.Applicants.NotificationEngineOptions>()
    .Bind(builder.Configuration.GetSection(OptimaFY.OptimumCore.Application.Applicants.NotificationEngineOptions.SectionName));

if (string.Equals(builder.Configuration["Ocr:Provider"], "Http", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<
        OptimaFY.OptimumCore.Application.Applicants.IDocumentOcrEngine,
        OptimaFY.OptimumCore.Application.Applicants.HttpDocumentOcrEngine>();
}
else
{
    builder.Services.AddScoped<
        OptimaFY.OptimumCore.Application.Applicants.IDocumentOcrEngine,
        OptimaFY.OptimumCore.Application.Applicants.StubDocumentOcrEngine>();
}

builder.Services.AddSingleton<
    OptimaFY.OptimumCore.Application.Applicants.ILoaPdfRenderer,
    OptimaFY.OptimumCore.Application.Applicants.SimpleLoaPdfRenderer>();
builder.Services.AddHttpClient<
        OptimaFY.OptimumCore.Application.Applicants.IApplicantNotificationGateway,
        OptimaFY.OptimumCore.Application.Applicants.NotificationEngineApplicantNotifications>(
    client => client.Timeout = TimeSpan.FromSeconds(5));

builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantActivities>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantPackageCatalog>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantCaseDocuments>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantDrafts>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantPayments>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantCaseSubmission>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantCaseService>();
builder.Services.AddScoped<OptimaFY.OptimumCore.Application.Applicants.ApplicantDraftReminderJob>();
builder.Services.AddHostedService<OptimaFY.OptimumCore.Application.Applicants.ApplicantDraftReminderHostedService>();

builder.Services.AddHostedService<AccessBootstrap>();

// The country and currency masters ship with the platform: seeded idempotently so a fresh database can
// create a client on day one, and never overwritten, so an operator's edit survives a restart.
builder.Services.AddHostedService<OptimaFY.OptimumCore.Application.Lookups.LookupSeeder>();

// The flat sets - document types, genders, marital statuses, languages - are seeded the same way: inserted only
// when missing, so an administrator's edit is never undone by a restart.
builder.Services.AddHostedService<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSeeder>();

// Finally the organisation tree itself - Operations/Finance/IT, the India/UAE/KSA offices with their
// calendars, and the operational teams. Registered after AccessBootstrap because it hangs off the root
// bootstrap creates, and after the country master because an office's calendar points at it.
builder.Services.AddHostedService<OrgStructureSeeder>();

builder.Services.AddOptimaFyConsumer<CaseEventsConsumer>(builder.Configuration);

var app = builder.Build();

app.UseOptimaFyPipeline();
app.MapOptimumCoreEndpoints();

app.Run();
