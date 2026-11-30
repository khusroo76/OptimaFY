using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Workflows;

public sealed class WorkflowPersistenceTests
{
    private const string RuntimeConnectionString =
        "Server=localhost,14334;Database=OptimaWF_DB;User Id=optimafy_workflow;Password=runtime-secret;TrustServerCertificate=True";

    private const string MigrationConnectionString =
        "Server=localhost,14334;Database=OptimaWF_DB;User Id=optimafy_workflow_deploy;Password=deploy-secret;TrustServerCertificate=True";

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();

    [Fact]
    public void Engine_enabled_with_persistence_and_no_connection_string_fails_fast()
    {
        var options = new WorkflowOptions { Enabled = true };

        var error = Assert.Throws<InvalidOperationException>(
            () => WorkflowPersistence.Plan(options, Configuration()));

        // The message has to name the key to set and the failure it prevents.
        Assert.Contains("ConnectionStrings:WorkflowDb", error.Message);
        Assert.Contains("in-memory", error.Message);
    }

    [Fact]
    public void Registration_fails_fast_when_persistence_has_nowhere_to_write()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var error = Assert.Throws<InvalidOperationException>(() => services.AddOptimaFyWorkflows(Configuration(
            ("Workflows:Enabled", "true"),
            ("Workflows:UseEntityFrameworkPersistence", "true"))));

        Assert.Contains("no workflow database connection string", error.Message);
    }

    [Fact]
    public void Disabled_engine_never_requires_a_database()
    {
        var plan = WorkflowPersistence.Plan(new WorkflowOptions { Enabled = false }, Configuration());

        Assert.False(plan.UseEntityFrameworkPersistence);
        Assert.Null(plan.ConnectionString);
    }

    [Fact]
    public void In_memory_persistence_is_an_explicit_option_and_is_allowed()
    {
        var options = new WorkflowOptions { Enabled = true, UseEntityFrameworkPersistence = false };

        var plan = WorkflowPersistence.Plan(options, Configuration());

        Assert.False(plan.UseEntityFrameworkPersistence);
        Assert.Null(plan.ConnectionString);
    }

    [Fact]
    public void Named_connection_string_is_resolved_and_reused_for_migrations()
    {
        var options = new WorkflowOptions { Enabled = true };

        var plan = WorkflowPersistence.Plan(options, Configuration(
            ("ConnectionStrings:WorkflowDb", RuntimeConnectionString)));

        Assert.True(plan.UseEntityFrameworkPersistence);
        Assert.Equal(RuntimeConnectionString, plan.ConnectionString);
        Assert.Equal(RuntimeConnectionString, plan.MigrationConnectionString);
        Assert.True(plan.MigrationConnectionStringIsInferred);
    }

    [Fact]
    public void Explicit_connection_string_wins_over_the_named_one()
    {
        var options = new WorkflowOptions { Enabled = true, ConnectionString = "explicit-runtime" };

        var plan = WorkflowPersistence.Plan(options, Configuration(
            ("ConnectionStrings:WorkflowDb", RuntimeConnectionString)));

        Assert.Equal("explicit-runtime", plan.ConnectionString);
    }

    [Fact]
    public void Migration_connection_string_is_resolved_separately_from_the_runtime_one()
    {
        var options = new WorkflowOptions
        {
            Enabled = true,
            ConnectionStringName = WorkflowPersistence.RuntimeKey,
        };

        var plan = WorkflowPersistence.Plan(options, Configuration(
            ("ConnectionStrings:Workflows", RuntimeConnectionString),
            ("ConnectionStrings:WorkflowsMigrations", MigrationConnectionString)));

        Assert.Equal(RuntimeConnectionString, plan.ConnectionString);
        Assert.Equal(MigrationConnectionString, plan.MigrationConnectionString);
        Assert.False(plan.MigrationConnectionStringIsInferred);

        // Only the connection string that is allowed to change the schema is handed to Elsa.
        Assert.Equal(RuntimeConnectionString, plan.Active(runMigrations: false));
        Assert.Equal(MigrationConnectionString, plan.Active(runMigrations: true));
    }

    [Fact]
    public void Registration_publishes_the_plan_it_acted_on()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimaFyWorkflows(Configuration(
            ("Workflows:Enabled", "true"),
            ("Workflows:UseEntityFrameworkPersistence", "true"),
            ("Workflows:ConnectionStringName", "Workflows"),
            ("Workflows:EnableHttpActivities", "false"),
            ("Workflows:EnableScheduling", "false"),
            ("ConnectionStrings:Workflows", RuntimeConnectionString)));

        using var provider = services.BuildServiceProvider();
        var plan = provider.GetRequiredService<WorkflowPersistencePlan>();

        Assert.True(plan.UseEntityFrameworkPersistence);
        Assert.Equal(RuntimeConnectionString, plan.ConnectionString);
        Assert.Equal(RuntimeConnectionString, plan.MigrationConnectionString);
    }

    [Fact]
    public void Persistence_defaults_match_the_provisioned_database()
    {
        var options = new WorkflowOptions();

        Assert.Equal("Elsa", options.Schema);
        Assert.Equal("__ElsaMigrationsHistory", options.MigrationsHistoryTable);
        Assert.True(options.UseEntityFrameworkPersistence);
        Assert.False(options.RunMigrations);
        Assert.Equal(WorkflowPersistence.MigrationKey, options.MigrationConnectionStringName);
    }
}
