using Elsa.Workflows.Management;
using Elsa.Workflows.Management.Services;
using Elsa.Workflows.Management.Stores;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Workflows;

/// <summary>
/// Pins the definition-caching topology, because it is what makes the per-execution cost of OptimaWF
/// independent of the database. Elsa 3.10.2 materialises a workflow definition once, caches the
/// materialised graph in <c>IMemoryCache</c>, and serves every later execution from that cache; the
/// store is read again only when the cache is evicted (on publish) or the process restarts. If an
/// upgrade ever stops registering the decorators below, every dispatch would silently go back to
/// loading and materialising the definition from <c>OptimaWF_DB</c>.
/// </summary>
public sealed class WorkflowCachingTests
{
    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();

    private static ServiceProvider Engine()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimaFyWorkflows(Configuration(
            ("Workflows:Enabled", "true"),

            // In-memory persistence keeps the test away from SQL Server; the caching decorators are
            // registered by the management feature regardless of which store sits underneath.
            ("Workflows:UseEntityFrameworkPersistence", "false"),
            ("Workflows:EnableHttpActivities", "false"),
            ("Workflows:EnableScheduling", "false"),
            ("Workflows:ExposeApi", "false")));

        return services.BuildServiceProvider();
    }

    [Fact]
    public void Definitions_are_served_from_the_caching_store_not_the_persistence_store()
    {
        using var provider = Engine();

        var store = provider.GetRequiredService<IWorkflowDefinitionStore>();

        Assert.IsType<CachingWorkflowDefinitionStore>(store);
    }

    [Fact]
    public void The_definition_service_is_the_caching_decorator()
    {
        using var provider = Engine();

        var service = provider.GetRequiredService<IWorkflowDefinitionService>();

        Assert.IsType<CachingWorkflowDefinitionService>(service);
    }

    [Fact]
    public void The_cache_manager_is_registered_so_publishing_can_evict_by_definition_id()
    {
        using var provider = Engine();

        Assert.NotNull(provider.GetRequiredService<IWorkflowDefinitionCacheManager>());
    }
}
