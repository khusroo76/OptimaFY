using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application;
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
/// In-memory OptimumCore: the real services over an InMemory database, so the tests exercise the
/// validators, the audit trail and the caseload ledger rather than a stub of them. Creating the
/// database also applies the <c>HasData</c> catalogue, exactly like a migration would.
/// </summary>
internal sealed class OptimumCoreHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 4, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;

    private OptimumCoreHarness(ServiceProvider provider, FixedSystemClock clock)
    {
        _provider = provider;
        Clock = clock;
    }

    /// <summary>The clock every service reads, so a test can advance past an OTP expiry or a lock window.</summary>
    public FixedSystemClock Clock { get; }

    public static async Task<OptimumCoreHarness> CreateAsync(
        ICurrentUser? actor = null,
        DateTimeOffset? now = null,
        AuthOptions? authOptions = null)
    {
        var services = new ServiceCollection();
        var database = $"optimum-core-{Guid.NewGuid():N}";
        var clock = new FixedSystemClock(now ?? Now);
        services.AddLogging();
        services.AddDbContext<OptimumCoreDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddSingleton<ISystemClock>(clock);
        services.AddSingleton<ICurrentUser>(actor ?? TestCurrentUser.Administrator);
        services.AddScoped<UserAuditLog>();
        services.AddScoped<RoleCatalogService>();
        services.AddScoped<UserAdmin>();
        services.AddScoped<UserDirectory>();
        services.AddScoped<OrgUnitService>();
        services.AddScoped<CaseloadTracker>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientDirectory>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.KamDirectory>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationAdmin>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Clients.ClientConfigurationReader>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.WorkflowDefinitionCatalog>();
        services.AddScoped<OptimaFY.OptimumCore.Application.Definitions.CheckDefinitionCatalog>();
        services.AddSingleton<IOptions<JwtOptions>>(Options.Create(new JwtOptions
        {
            Issuer = "optima-fy-optimum-core",
            Audience = "optima-fy",
        }));
        services.AddScoped<TokenService>();
        services.AddScoped<CredentialStore>();
        services.AddScoped<OtpChallenges>();
        services.AddScoped<PasswordSignIn>();
        services.AddScoped<AgentDirectory>();
        services.AddSingleton<IOptions<AuthOptions>>(Options.Create(authOptions ?? new AuthOptions()));

        var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>().Database.EnsureCreatedAsync();
        }

        return new OptimumCoreHarness(provider, clock);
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

    /// <summary>HQ → RYD (Region) → VAL (Department) → SEC (Section) → TEAM (Team).</summary>
    public async Task<OrgUnit[]> ChainAsync()
    {
        var root = await RootAsync();
        var units = new List<OrgUnit> { root };
        var parent = root;

        foreach (var (code, name) in new[] { ("RYD", "Riyadh"), ("VAL", "Validation"), ("SEC", "Section A"), ("TEAM", "Team One") })
        {
            var createdBy = parent;

            parent = await WriteAsync(async services =>
            {
                var result = await services.GetRequiredService<OrgUnitService>()
                    .CreateAsync(new CreateOrgUnitRequest(code, name, createdBy.Id), CancellationToken.None);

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

    public ValueTask DisposeAsync() => _provider.DisposeAsync();
}
