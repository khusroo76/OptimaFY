using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The roster cannot be bootstrapped through the API: registering an agent requires the
/// administrator role, and no agent exists to hold it. <see cref="AccessBootstrap"/> closes that
/// loop exactly once, and only for an empty roster.
/// </summary>
public sealed class AccessBootstrapTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static ServiceProvider Provider()
    {
        var database = $"identity-{Guid.NewGuid():N}";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<OptimumCoreDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddSingleton<ISystemClock>(new FixedSystemClock(Now));
        services.AddSingleton<ICurrentUser>(TestCurrentUser.Administrator);
        services.AddScoped<UserAuditLog>();
        services.AddScoped<OrgUnitService>();
        services.AddScoped<CredentialStore>();

        return services.BuildServiceProvider();
    }

    private static AccessBootstrap Bootstrap(
        IServiceProvider provider,
        AccessBootstrapOptions? options = null) =>
        new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options ?? new AccessBootstrapOptions()),
            new FixedSystemClock(Now),
            NullLogger<AccessBootstrap>.Instance);

    private static async Task<List<Agent>> AgentsAsync(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>();
        return await db.Agents.ToListAsync();
    }

    [Fact]
    public async Task Seeds_one_administrator_when_the_roster_is_empty()
    {
        using var provider = Provider();

        await Bootstrap(provider).StartAsync(CancellationToken.None);

        var agents = await AgentsAsync(provider);

        var agent = Assert.Single(agents);
        Assert.Equal("EMP-1001", agent.EmployeeCode);
        Assert.Equal([Roles.Admin], agent.Roles);
        Assert.True(agent.IsActive);
        Assert.Equal(Now, agent.CreatedAt);
    }

    [Fact]
    public async Task Leaves_an_existing_roster_untouched()
    {
        using var provider = Provider();

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>();
            db.Agents.Add(Agent.Register(
                "EMP-2002", "agent@optimafy.local", "Real Agent", "Riyadh", [Roles.ValidationAgent], Now));
            await db.SaveChangesAsync();
        }

        await Bootstrap(provider).StartAsync(CancellationToken.None);

        var agents = await AgentsAsync(provider);

        var agent = Assert.Single(agents);
        Assert.Equal("EMP-2002", agent.EmployeeCode);
    }

    [Fact]
    public async Task Does_nothing_when_disabled()
    {
        using var provider = Provider();

        await Bootstrap(provider, new AccessBootstrapOptions { Enabled = false })
            .StartAsync(CancellationToken.None);

        Assert.Empty(await AgentsAsync(provider));
    }

    [Fact]
    public async Task Uses_the_configured_identity()
    {
        using var provider = Provider();

        await Bootstrap(provider, new AccessBootstrapOptions
        {
            EmployeeCode = "EMP-9009",
            Email = "ops@optimafy.local",
            FullName = "Operations Lead",
            Branch = "Jeddah",
        }).StartAsync(CancellationToken.None);

        var agent = Assert.Single(await AgentsAsync(provider));
        Assert.Equal("EMP-9009", agent.EmployeeCode);
        Assert.Equal("Jeddah", agent.Branch);
        Assert.Equal("Operations Lead", agent.FullName);
    }

    [Fact]
    public async Task Seeds_a_sign_in_credential_when_a_password_is_configured()
    {
        using var provider = Provider();

        await Bootstrap(provider, new AccessBootstrapOptions { SeedPassword = "Optima#2026-dev" })
            .StartAsync(CancellationToken.None);

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>();
        var credential = Assert.Single(await db.Credentials.ToListAsync());
        var agent = Assert.Single(await db.Agents.ToListAsync());

        Assert.Equal(UserType.Internal, credential.UserType);
        Assert.Equal(agent.Id, credential.SubjectId);
        Assert.Equal("emp-1001", credential.Identifier);
        Assert.True(PasswordHasher.Verify("Optima#2026-dev", credential.PasswordHash));
    }

    [Fact]
    public async Task Seeds_no_credential_when_no_password_is_configured()
    {
        using var provider = Provider();

        await Bootstrap(provider).StartAsync(CancellationToken.None);

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>();

        Assert.Empty(await db.Credentials.ToListAsync());
    }
}
