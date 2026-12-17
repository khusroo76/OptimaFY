using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>An authenticated caller for the audit trail, without an HTTP request.</summary>
internal sealed class TestCurrentUser : ICurrentUser
{
    private const string AdministratorRole = OptimaFY.Core.Security.Roles.Admin;

    public static readonly TestCurrentUser Administrator = new("Test Administrator");

    private TestCurrentUser(string name)
    {
        SubjectId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        SubjectName = name;
    }

    public Guid SubjectId { get; }

    public string SubjectName { get; }

    public CaseActor Actor => CaseActor.Admin;

    public IReadOnlyCollection<string> Roles { get; } = new[] { AdministratorRole };

    public bool IsInRole(string role) => role == AdministratorRole;

    public bool IsAuthenticated => true;
}

/// <summary>
/// Stands in for CaseEngine's in-flight surface: the guards and the deactivation cascade are the only
/// things OptimumCore asks of it, so a list of open cases is all a test needs.
/// </summary>
internal sealed class TestInFlightCases : IInFlightCaseGateway
{
    private readonly List<InFlightCase> _cases = [];

    /// <summary>Cases that reached a terminal stage: they still count toward the client's total, never as in flight.</summary>
    private readonly List<InFlightCase> _closed = [];

    /// <summary>Simulates an unreachable CaseEngine: every call must fail closed.</summary>
    public bool Unavailable { get; set; }

    public List<string> Deactivated { get; } = [];

    /// <summary>A case reached a terminal stage: it must stop counting as in flight.</summary>
    public TestInFlightCases Close(string clientCode)
    {
        _closed.AddRange(_cases.Where(item =>
            string.Equals(item.ClientCode, clientCode, StringComparison.OrdinalIgnoreCase)));

        _cases.RemoveAll(item =>
            string.Equals(item.ClientCode, clientCode, StringComparison.OrdinalIgnoreCase));

        return this;
    }

    public TestInFlightCases Open(string clientCode, string? definitionId = null, params string[] checkCodes)
    {
        _cases.Add(new InFlightCase(
            Guid.NewGuid(),
            $"FY-TEST-{_cases.Count + 1:D5}",
            clientCode,
            "InProgress",
            definitionId,
            definitionId is null ? null : 1,
            checkCodes,
            IsPinned: definitionId is not null));

        return this;
    }

    public Task<Result<InFlightCases>> GetAsync(InFlightCaseQuery query, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<InFlightCases>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        var matches = _cases.Where(item =>
            (string.IsNullOrWhiteSpace(query.ClientCode)
                || string.Equals(item.ClientCode, query.ClientCode, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(query.DefinitionId)
                || !item.IsPinned
                || string.Equals(item.DefinitionId, query.DefinitionId, StringComparison.Ordinal))
            && (string.IsNullOrWhiteSpace(query.CheckCode)
                || !item.IsPinned
                || item.CheckCodes.Contains(query.CheckCode, StringComparer.OrdinalIgnoreCase)));

        return Task.FromResult(Result<InFlightCases>.Ok(new InFlightCases(matches.ToArray())));
    }

    public Task<Result<ClientCaseCounts>> CountAsync(string clientCode, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<ClientCaseCounts>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        var inFlight = _cases.Count(item =>
            string.Equals(item.ClientCode, clientCode, StringComparison.OrdinalIgnoreCase));

        var closed = _closed.Count(item =>
            string.Equals(item.ClientCode, clientCode, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(Result<ClientCaseCounts>.Ok(new ClientCaseCounts(closed + inFlight, inFlight)));
    }

    public Task<Result<int>> DeactivateClientAsync(
        string clientCode,
        string reason,
        CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<int>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        Deactivated.Add(clientCode);

        var cancelled = _cases.RemoveAll(item =>
            string.Equals(item.ClientCode, clientCode, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(Result<int>.Ok(cancelled));
    }
}

/// <summary>
/// Stands in for CaseEngine's by-applicant surface: the dashboard's case list and the profile lock are the only
/// things OptimumCore asks of it, so a list of cases is all a test needs.
/// </summary>
internal sealed class TestApplicantCases : IApplicantCaseGateway
{
    private readonly List<ApplicantCase> _cases = [];

    /// <summary>Simulates an unreachable CaseEngine: the dashboard degrades and the profile edit fails closed.</summary>
    public bool Unavailable { get; set; }

    public TestApplicantCases Open(
        Guid applicantId,
        string stage = "InProgress",
        string? packageCode = "PACK_STANDARD")
    {
        _cases.Add(new ApplicantCase(
            Guid.NewGuid(),
            $"FY-APP-{_cases.Count + 1:D5}",
            "ACME",
            stage,
            stage == "Finalised" ? "Finalised" : "InProgress",
            stage,
            packageCode,
            OptimumCoreHarness.Now,
            OptimumCoreHarness.Now,
            stage is "Finalised" or "HandedToQa" or "Cancelled" ? OptimumCoreHarness.Now : null));

        return this;
    }

    public Task<Result<ApplicantCases>> GetAsync(Guid applicantId, CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<ApplicantCases>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        return Task.FromResult(Result<ApplicantCases>.Ok(new ApplicantCases(
            _cases.Where(item => item.ClientCode is not null).ToArray())));
    }

    public List<ApplicantIntakeRequest> Intakes { get; } = [];

    /// <summary>Simulates CaseEngine refusing the intake (for example an unready client).</summary>
    public bool RefuseIntake { get; set; }

    /// <summary>The case detail the internal lookup answers with.</summary>
    public ApplicantCaseDetail? Detail { get; set; }

    private int _references;

    public Task<Result<ApplicantCaseCreated>> SubmitIntakeAsync(
        ApplicantIntakeRequest request,
        CancellationToken cancellationToken = default)
    {
        Intakes.Add(request);

        if (Unavailable)
        {
            return Task.FromResult(Result<ApplicantCaseCreated>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        if (RefuseIntake)
        {
            return Task.FromResult(Result<ApplicantCaseCreated>.Fail(
                AppError.Validation("intake", "CaseEngine refused the intake.")));
        }

        _references++;
        var reference = $"032026-{request.ClientCode}-{_references:D6}";
        var created = new ApplicantCaseCreated(
            Guid.NewGuid(), reference, request.ApplicantId, "Submitted", "None", "InProgress",
            request.PackageCode, null, null, OptimumCoreHarness.Now);

        _cases.Add(new ApplicantCase(
            created.CaseId, reference, request.ClientCode, "Submitted", "None", "InProgress",
            request.PackageCode, OptimumCoreHarness.Now, OptimumCoreHarness.Now, null));

        Created?.Invoke(request, created);

        return Task.FromResult(Result<ApplicantCaseCreated>.Ok(created));
    }

    /// <summary>Lets the corporate case gateway pick up what the intake created (the corporate submitter).</summary>
    public Action<ApplicantIntakeRequest, ApplicantCaseCreated>? Created { get; set; }

    public Task<Result<ApplicantCaseDetail>> GetCaseAsync(
        Guid applicantId,
        string referenceNumber,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        var detail = Detail;

        return detail is not null
               && string.Equals(detail.ReferenceNumber, referenceNumber, StringComparison.OrdinalIgnoreCase)
               && string.Equals(detail.ApplicantId, applicantId.ToString("D"), StringComparison.Ordinal)
            ? Task.FromResult(Result<ApplicantCaseDetail>.Ok(detail))
            : Task.FromResult(Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.NotFound, $"Case '{referenceNumber}' does not exist."));
    }
}

/// <summary>
/// Stands in for CaseEngine's by-corporate surface: the corporate case dashboard, the IMS Applications tab
/// and the ownership check of one reference. A submission through the intake is recorded here too, so the
/// submitter stamp is visible to the dashboard read.
/// </summary>
internal sealed class TestCorporateCases : ICorporateCaseGateway
{
    private readonly List<(Guid CorporateId, CorporateCaseSummary Summary)> _cases = [];

    public bool Unavailable { get; set; }

    public ApplicantCaseDetail? Detail { get; set; }

    public TestCorporateCases Seed(
        Guid corporateId,
        string referenceNumber = "FY-B2B-0001",
        string stage = "Submitted",
        string portalStatus = "InProgress",
        string? submittedByUserId = null,
        string? submittedByUserName = null,
        string? applicantName = "Layla Hassan",
        DateTimeOffset? submittedAt = null,
        string clientCode = "ACME")
    {
        var at = submittedAt ?? OptimumCoreHarness.Now;

        _cases.Add((corporateId, new CorporateCaseSummary(
            Guid.NewGuid(), referenceNumber, clientCode, stage, "None", portalStatus, "PACK_STANDARD",
            at, at,
            stage is "Finalised" or "HandedToQa" or "Cancelled" ? at : null,
            corporateId, submittedByUserId, submittedByUserName, applicantName)));

        return this;
    }

    public void Record(ApplicantIntakeRequest request, ApplicantCaseCreated created)
    {
        if (request.SubmittedByCorporateId is not { } corporateId)
        {
            return;
        }

        _cases.Add((corporateId, new CorporateCaseSummary(
            created.CaseId,
            created.ReferenceNumber,
            request.ClientCode,
            created.Stage,
            created.Status,
            created.PortalStatus,
            created.PackageCode,
            created.SubmittedAt,
            created.SubmittedAt,
            null,
            corporateId,
            request.SubmittedByUserId,
            request.SubmittedByUserName,
            request.ApplicantName)));
    }

    public Task<Result<CorporateCasesPayload>> GetAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default) =>
        Unavailable
            ? Task.FromResult(Result<CorporateCasesPayload>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."))
            : Task.FromResult(Result<CorporateCasesPayload>.Ok(new CorporateCasesPayload(
                corporateId,
                _cases.Where(item => item.CorporateId == corporateId)
                    .Select(item => item.Summary)
                    .ToArray())));

    public Task<Result<ApplicantCaseDetail>> GetCaseAsync(
        Guid corporateId,
        string referenceNumber,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.DependencyUnavailable, "CaseEngine is not reachable."));
        }

        var detail = Detail;

        return detail is not null
               && string.Equals(detail.ReferenceNumber, referenceNumber, StringComparison.OrdinalIgnoreCase)
            ? Task.FromResult(Result<ApplicantCaseDetail>.Ok(detail))
            : Task.FromResult(Result<ApplicantCaseDetail>.Fail(
                ErrorCodes.NotFound, $"Case '{referenceNumber}' does not exist."));
    }
}

/// <summary>Stands in for the notification engine's recipient history.</summary>
internal sealed class TestNotifications : IApplicantNotificationGateway
{
    public List<ApplicantNotificationRecord> Records { get; } = [];

    public bool Unavailable { get; set; }

    public Task<Result<IReadOnlyList<ApplicantNotificationRecord>>> ListForRecipientAsync(
        string recipient,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(Result<IReadOnlyList<ApplicantNotificationRecord>>.Fail(
                ErrorCodes.DependencyUnavailable, "The notification engine is not reachable."));
        }

        return Task.FromResult(Result<IReadOnlyList<ApplicantNotificationRecord>>.Ok(
            Records.Where(record => string.Equals(record.Recipient, recipient, StringComparison.OrdinalIgnoreCase))
                .ToArray()));
    }
}

/// <summary>
/// In-memory OptimumCore: the real services over an InMemory database, so the tests exercise the
/// validators, the audit trail and the caseload ledger rather than a stub of them. Creating the
/// database also applies the <c>HasData</c> catalogue, exactly like a migration would.
/// </summary>
internal sealed class OptimumCoreHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 4, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;

    private OptimumCoreHarness(
        ServiceProvider provider,
        FixedSystemClock clock,
        TestInFlightCases inFlight,
        TestApplicantCases applicantCases,
        TestCorporateCases corporateCases,
        TestNotifications notifications)
    {
        _provider = provider;
        Clock = clock;
        InFlight = inFlight;
        ApplicantCases = applicantCases;
        CorporateCases = corporateCases;
        Notifications = notifications;
    }

    /// <summary>The clock every service reads, so a test can advance past an OTP expiry or a lock window.</summary>
    public FixedSystemClock Clock { get; }

    /// <summary>The case engine's in-flight state as the client master sees it.</summary>
    public TestInFlightCases InFlight { get; }

    /// <summary>The case engine's by-applicant state as the applicant portal sees it.</summary>
    public TestApplicantCases ApplicantCases { get; }

    /// <summary>The case engine's by-corporate state as the corporate portal sees it.</summary>
    public TestCorporateCases CorporateCases { get; }

    /// <summary>The notification engine's recipient history as the applicant portal sees it.</summary>
    public TestNotifications Notifications { get; }

    public static async Task<OptimumCoreHarness> CreateAsync(
        ICurrentUser? actor = null,
        DateTimeOffset? now = null,
        AuthOptions? authOptions = null)
    {
        var services = new ServiceCollection();
        var database = $"optimum-core-{Guid.NewGuid():N}";
        var clock = new FixedSystemClock(now ?? Now);
        var inFlight = new TestInFlightCases();
        var applicantCases = new TestApplicantCases();
        var corporateCases = new TestCorporateCases();
        var notifications = new TestNotifications();
        applicantCases.Created = corporateCases.Record;
        services.AddLogging();
        services.AddDbContext<OptimumCoreDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddSingleton<ISystemClock>(clock);
        services.AddSingleton<ICurrentUser>(actor ?? TestCurrentUser.Administrator);
        services.AddSingleton<IInFlightCaseGateway>(inFlight);
        services.AddSingleton<IApplicantCaseGateway>(applicantCases);
        services.AddSingleton<ICorporateCaseGateway>(corporateCases);
        services.AddSingleton<IApplicantNotificationGateway>(notifications);
        services.AddSingleton<IMrzReader, PassportMrzReader>();
        services.AddSingleton<IDocumentOcrEngine, StubDocumentOcrEngine>();
        services.AddSingleton<ILoaPdfRenderer, SimpleLoaPdfRenderer>();
        services.AddSingleton<IOptions<PaymentOptions>>(Options.Create(new PaymentOptions()));
        services.AddSingleton<IOptions<ApplicantDraftReminderOptions>>(Options.Create(new ApplicantDraftReminderOptions()));
        services.AddSingleton<IOptions<OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceOptions>>(
            Options.Create(new OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceOptions()));
        services.AddScoped<ApplicantActivities>();
        services.AddScoped<ApplicantPackageCatalog>();
        services.AddScoped<ApplicantCaseDocuments>();
        services.AddScoped<ApplicantDrafts>();
        services.AddScoped<ApplicantPayments>();
        services.AddScoped<ApplicantCaseSubmission>();
        services.AddScoped<ApplicantCaseService>();
        services.AddScoped<ApplicantDraftReminderJob>();
        services.AddScoped<ApplicantDirectory>();
        services.AddScoped<ApplicantCredentials>();
        services.AddScoped<ApplicantNotifications>();
        services.AddScoped<ApplicantRegistration>();
        services.AddScoped<ApplicantProfiles>();
        services.AddScoped<ApplicantDocuments>();
        services.AddScoped<ApplicantPasswords>();
        services.AddScoped<ApplicantAuthentication>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateCredentials>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateNotifications>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateProfiles>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateRegistration>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateAuthentication>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporatePasswords>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateDirectory>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateMembers>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateGate>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateCases>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateBilling>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateInbox>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateFeedback>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Corporates.CorporateInvoiceSchedulerJob>();
        services.AddScoped<UserAuditLog>();
        services.AddScoped<RoleCatalogService>();
        services.AddScoped<UserAdmin>();
        services.AddScoped<UserDirectory>();
        services.AddScoped<OrgUnitService>();
        services.AddScoped<TeamAdmin>();
        services.AddScoped<CaseloadTracker>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientDirectory>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.KamDirectory>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientCheckAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationReader>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.CheckKeywordAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientReferenceCodeAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientCounters>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAuditLog>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientTatAdmin>();
        services.AddSingleton<IWorkingDayCalendar>(new WorkingDayCalendar(new WorkingDayOptions
        {
            TimeZoneId = "UTC",
            WorkingDays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday"],
            StartTime = "08:00",
            EndTime = "16:00",
            Holidays = [],
        }));
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientPackageAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientPersonalDataAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientReports>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.LookupAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataUsageLog>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.CurrencyRateAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSource>();
        services.AddScoped<OptimaFY.Core.Validation.ICheckOptionSource>(provider =>
            provider.GetRequiredService<OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSource>());
        services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.WorkflowDefinitionCatalog>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.CheckDefinitionCatalog>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.CheckPackageCatalog>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Intake.IntakeResolver>();
        services.AddSingleton<IOptions<JwtOptions>>(Options.Create(new JwtOptions
        {
            Issuer = "optima-fy-optimum-core",
            Audience = "optima-fy",
        }));
        services.AddScoped<TokenService>();
        services.AddScoped<CredentialStore>();
        services.AddScoped<OtpChallenges>();
        services.AddScoped<AuthSessions>();
        services.AddScoped<ITokenDenylist>(provider => provider.GetRequiredService<AuthSessions>());
        services.AddScoped<PasswordSignIn>();
        services.AddScoped<AgentDirectory>();
        services.AddSingleton<IOptions<AuthOptions>>(Options.Create(authOptions ?? new AuthOptions()));

        var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>().Database.EnsureCreatedAsync();
        }

        return new OptimumCoreHarness(provider, clock, inFlight, applicantCases, corporateCases, notifications);
    }

    public async Task<T> ReadAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = _provider.CreateScope();

        return await work(scope.ServiceProvider);
    }

    public async Task WriteAsync(Func<IServiceProvider, Task> work)
    {
        using var scope = _provider.CreateScope();

        await work(scope.ServiceProvider);
    }

    public Task<T> WriteAsync<T>(Func<IServiceProvider, Task<T>> work) => ReadAsync(work);

    /// <summary>The level-1 unit the bootstrap creates.</summary>
    public Task<OrgUnit> RootAsync() => WriteAsync(async services =>
    {
        var result = await services.GetRequiredService<OrgUnitService>()
            .EnsureRootAsync("HQ", "OptimaFY", CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Message);

        return result.Value;
    });

    /// <summary>
    /// HQ (Organization) → OPS (Department) → IND (Unit, carries the India calendar) → VAL (Team).
    /// The four-level chain every organisation test walks.
    /// </summary>
    public async Task<OrgUnit[]> ChainAsync()
    {
        // An office's calendar points at a country master row, so the master has to exist first.
        await SeedLookupsAsync();

        var root = await RootAsync();
        var units = new List<OrgUnit> { root };
        var parent = root;

        foreach (var (code, name) in new[] { ("OPS", "Operations"), ("IND", "India"), ("VAL", "Validation") })
        {
            var createdBy = parent;

            // U1: only an office carries a calendar, and a Unit cannot be created without one.
            var calendar = code == "IND"
                ? new UnitCalendarRequest(
                    "IN",
                    "Chennai",
                    ["monday", "tuesday", "wednesday", "thursday", "friday"],
                    new TimeOnly(9, 0),
                    new TimeOnly(18, 0),
                    330)
                : null;

            parent = await WriteAsync(async services =>
            {
                var result = await services.GetRequiredService<OrgUnitService>()
                    .CreateAsync(
                        new CreateOrgUnitRequest(code, name, createdBy.Id, calendar),
                        CancellationToken.None);

                Assert.True(result.IsSuccess, result.Error?.Message);

                return await services.GetRequiredService<OptimumCoreDbContext>()
                    .OrgUnits.SingleAsync(unit => unit.Id == result.Value.Id);
            });

            units.Add(parent);
        }

        return units.ToArray();
    }

    /// <summary>Seeds a roster member directly: client tests need a KAM the client can point at.</summary>
    public Task<Agent> SeedAgentAsync(
        string employeeCode,
        IEnumerable<string> roles,
        string? fullName = null) => WriteAsync(async services =>
    {
        var db = services.GetRequiredService<OptimumCoreDbContext>();
        var agent = Agent.Register(
            employeeCode,
            $"{employeeCode.ToLowerInvariant()}@optimafy.test",
            fullName ?? $"User {employeeCode}",
            "Riyadh",
            roles,
            Now);

        db.Agents.Add(agent);
        await db.SaveChangesAsync();

        return agent;
    });

    /// <summary>Registers a client through the real service, so its validation runs.</summary>
    public async Task<Client> CreateClientAsync(
        string clientCode,
        Guid? kamAgentId = null,
        string? name = null)
    {
        var created = await WriteAsync(async services =>
            await services.GetRequiredService<OptimaFY.OptimumCore.Application.Clients.ClientAdmin>()
                .CreateAsync(new OptimaFY.OptimumCore.Application.Clients.CreateClientRequest(
                    clientCode, name ?? $"Client {clientCode}", "Riyadh, KSA", kamAgentId)));

        Assert.True(created.IsSuccess, created.Error?.Message);

        return await WriteAsync(async services => await services
            .GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(client => client.Id == created.Value.Id));
    }

    /// <summary>
    /// The office a staff member is seated in — the Unit of <see cref="ChainAsync"/>. U5': the root and a
    /// department are not seats, so roster tests must seat their people in an office.
    /// </summary>
    public async Task<OrgUnit> SeatUnitAsync() => (await ChainAsync())[2];

    /// <summary>
    /// Lays down the country and currency masters the same way start-up does: through the seeder, so the
    /// tests exercise the real idempotent path rather than a hand-built fixture.
    /// </summary>
    public Task<(int Countries, int Currencies)> SeedLookupsAsync() => WriteAsync(services =>
        OptimaFY.OptimumCore.Application.Lookups.LookupSeeder.SeedAsync(
            services.GetRequiredService<OptimumCoreDbContext>(), Now, CancellationToken.None));

    /// <summary>
    /// Lays down the flat reference-data sets exactly as start-up does - through the seeder - so a test proves the
    /// insert-if-missing path rather than a hand-built fixture.
    /// </summary>
    public Task<int> SeedReferenceDataAsync() => WriteAsync(services =>
        OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSeeder.SeedAsync(
            services.GetRequiredService<OptimumCoreDbContext>(), Now, CancellationToken.None));

    /// <summary>
    /// Puts the client in a country through the real service, so the snapshot and the usage row are taken exactly
    /// as they are in production. Registration leaves the country empty; publication requires it.
    /// </summary>
    public async Task<Client> SetClientCountryAsync(Guid clientId, string countryCode)
    {
        var updated = await WriteAsync(services =>
            services.GetRequiredService<OptimaFY.OptimumCore.Application.Clients.ClientAdmin>()
                .SetCountryAsync(clientId, countryCode));

        Assert.True(updated.IsSuccess, updated.Error?.Message);

        return await WriteAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(entity => entity.Id == clientId));
    }

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    /// <summary>
    /// A client an applicant can sign up against: the onboarding fixture's runnable record walked through
    /// submit → approve → publish, exactly as an operator would, so publication is proven not assumed.
    /// </summary>
    public async Task<Client> CreatePublishedClientAsync(string clientCode = "ACME")
    {
        var client = await ClientOnboardingFixture.PrepareAsync(this, clientCode);

        return await PublishAsync(client);
    }

    /// <summary>
    /// A second published client on the same global catalogue: the onboarding fixture creates the global
    /// workflow and check, which only one test client per harness can do.
    /// </summary>
    public async Task<Client> CreateAdditionalPublishedClientAsync(string clientCode)
    {
        var client = await CreateClientAsync(clientCode);
        await SetClientCountryAsync(client.Id, "SA");

        var checkId = await ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .CheckDefinitions
            .Where(definition => definition.CheckCode == "SALARY")
            .Select(definition => definition.Id)
            .SingleAsync());

        await WriteAsync(services => services.GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(ClientOnboardingFixture.DefinitionId)));
        await WriteAsync(services => services.GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));
        await WriteAsync(services => services.GetRequiredService<ClientPackageAdmin>()
            .AuthorAsync(client.Id, new AuthorClientPackageRequest(
                "PACK_STANDARD",
                "Standard package",
                ["SALARY"],
                [new ClientPackagePriceRequest("SAR", 500m), new ClientPackagePriceRequest("KWD", 40m)])));
        await WriteAsync(services => services.GetRequiredService<ClientPersonalDataAdmin>()
            .AddAsync(client.Id, new AddPersonalDataFieldRequest("APPLICANT_NAME", "Applicant name", "Text")));

        return await PublishAsync(client);
    }

    private async Task<Client> PublishAsync(Client client)
    {
        foreach (var step in new Func<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingAdmin, Task<OptimaFY.Core.Common.Results.Result<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingResponse>>>[]
                 {
                     admin => admin.SubmitAsync(client.Id),
                     admin => admin.ApproveAsync(client.Id),
                 })
        {
            var result = await WriteAsync(services => step(
                services.GetRequiredService<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingAdmin>()));

            Assert.True(result.IsSuccess, result.Error?.Message);
        }

        var published = await WriteAsync(services => services
            .GetRequiredService<OptimaFY.OptimumCore.Application.Clients.ClientOnboardingAdmin>()
            .PublishAsync(client.Id));

        Assert.True(published.IsSuccess, published.Error?.Message);

        return await ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(entity => entity.Id == client.Id));
    }
}
