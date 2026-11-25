using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.IdentityEngine.Application;
using OptimaFY.IdentityEngine.Domain;
using OptimaFY.IdentityEngine.Persistence;
using Xunit;

namespace OptimaFY.Tests.Identity;

/// <summary>
/// The roster cannot be bootstrapped through the API: registering an agent requires the
/// administrator role, and no agent exists to hold it. <see cref="IdentityBootstrap"/> closes that
/// loop exactly once, and only for an empty roster.
/// </summary>
public sealed class IdentityBootstrapTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static ServiceProvider Provider()
    {
        var database = $"identity-{Guid.NewGuid():N}";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<IdentityDbContext>(options => options.UseInMemoryDatabase(database));

        return services.BuildServiceProvider();
    }

    private static IdentityBootstrap Bootstrap(
        IServiceProvider provider,
        IdentityBootstrapOptions? options = null) =>
        new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options ?? new IdentityBootstrapOptions()),
            new FixedSystemClock(Now),
            NullLogger<IdentityBootstrap>.Instance);

    private static async Task<List<Agent>> AgentsAsync(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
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

        await Bootstrap(provider, new IdentityBootstrapOptions { Enabled = false })
            .StartAsync(CancellationToken.None);

        Assert.Empty(await AgentsAsync(provider));
    }

    [Fact]
    public async Task Uses_the_configured_identity()
    {
        using var provider = Provider();

        await Bootstrap(provider, new IdentityBootstrapOptions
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
}
