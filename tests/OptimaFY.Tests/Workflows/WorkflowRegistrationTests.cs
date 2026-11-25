using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Workflows;

public sealed class WorkflowRegistrationTests
{
    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();

    [Fact]
    public void Workflows_are_disabled_by_default_so_services_run_without_a_bpm_engine()
    {
        var options = new WorkflowOptions();

        Assert.False(options.Enabled);
        Assert.Equal("optimafy-case-lifecycle", OptimaFyDefinitions.CaseLifecycle);
        Assert.Equal("optimafy-insufficiency-escalation", OptimaFyDefinitions.InsufficiencyEscalation);
    }

    [Fact]
    public void Disabled_workflows_register_the_noop_orchestrator()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimaFyWorkflows(Configuration(("Workflows:Enabled", "false")));

        using var provider = services.BuildServiceProvider();
        var orchestrator = provider.GetRequiredService<IWorkflowOrchestrator>();

        Assert.IsType<NoOpWorkflowOrchestrator>(orchestrator);
        Assert.False(orchestrator.IsEnabled);
        Assert.Null(orchestrator.StartAsync("optimafy-case-lifecycle").GetAwaiter().GetResult());
    }

    [Fact]
    public void Enabled_workflows_register_the_elsa_orchestrator_without_touching_its_runtime()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimaFyWorkflows(Configuration(
            ("Workflows:Enabled", "true"),
            ("Workflows:UseEntityFrameworkPersistence", "false"),
            ("Workflows:EnableHttpActivities", "false"),
            ("Workflows:EnableScheduling", "false"),
            ("Workflows:ExposeApi", "false"),
            ("Workflows:AutoRegisterDefinitions", "true")));

        // The descriptor is asserted, not the instance: resolving it would boot the Elsa runtime
        // and is out of scope for a unit test.
        var descriptor = services.Single(service => service.ServiceType == typeof(IWorkflowOrchestrator));

        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.Equal(typeof(ElsaWorkflowOrchestrator), descriptor.ImplementationType);
    }

    [Fact]
    public void Workflow_options_are_registered_as_a_singleton_from_configuration()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimaFyWorkflows(Configuration(("Workflows:Enabled", "false")));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<WorkflowOptions>();

        Assert.False(options.Enabled);
        Assert.True(options.AutoRegisterDefinitions);
    }
}
