using System.Reflection;
using Elsa.Extensions;
using Elsa.Persistence.EFCore.Extensions;
using Elsa.Persistence.EFCore.Modules.Management;
using Elsa.Persistence.EFCore.Modules.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Security;

namespace OptimaFY.Core.Workflows;

public static class WorkflowExtensions
{
    /// <summary>
    /// Adds the Elsa BPM engine. Registered definitions are the ones in
    /// <paramref name="definitionAssembly"/> (defaults to this assembly) so each service can own
    /// its workflows while sharing the engine configuration.
    /// </summary>
    public static IServiceCollection AddOptimaFyWorkflows(
        this IServiceCollection services,
        IConfiguration configuration,
        Assembly? definitionAssembly = null)
    {
        var options = configuration.GetSection(WorkflowOptions.SectionName).Get<WorkflowOptions>()
                      ?? new WorkflowOptions();

        services.AddSingleton(options);

        // Definitions call the services back over HTTP; addresses and the internal key are bound once.
        var endpoints = configuration
                            .GetSection($"{WorkflowOptions.SectionName}:Endpoints")
                            .Get<WorkflowEndpoints>() ?? new WorkflowEndpoints();

        if (string.IsNullOrWhiteSpace(endpoints.InternalApiKey))
        {
            endpoints.InternalApiKey = configuration
                                           .GetSection(InternalApiKeyOptions.SectionName)
                                           .Get<InternalApiKeyOptions>()?.ApiKey
                                       ?? string.Empty;
        }

        CaseLifecycleWorkflow.Endpoints = endpoints;
        InsufficiencyEscalationWorkflow.Endpoints = endpoints;

        services.AddHttpClient("optimafy-workflows", client => client.Timeout = TimeSpan.FromSeconds(30));

        if (!options.Enabled)
        {
            services.TryAddSingleton<IWorkflowOrchestrator, NoOpWorkflowOrchestrator>();
            return services;
        }

        var connectionString = options.ConnectionString
                               ?? configuration.GetConnectionString(options.ConnectionStringName);

        var assembly = definitionAssembly ?? typeof(WorkflowExtensions).Assembly;

        services.AddElsa(elsa =>
        {
            if (options.UseEntityFrameworkPersistence && !string.IsNullOrWhiteSpace(connectionString))
            {
                elsa.UseWorkflowManagement(management =>
                    management.UseEntityFrameworkCore(ef => ef.UseSqlServer(connectionString)));

                elsa.UseWorkflowRuntime(runtime =>
                {
                    runtime.UseEntityFrameworkCore(ef => ef.UseSqlServer(connectionString));

                    if (options.AutoRegisterDefinitions)
                    {
                        runtime.AddWorkflowsFrom(assembly);
                    }
                });
            }
            else if (options.AutoRegisterDefinitions)
            {
                elsa.UseWorkflowRuntime(runtime => runtime.AddWorkflowsFrom(assembly));
            }

            if (options.EnableHttpActivities)
            {
                elsa.UseHttp();
            }

            if (options.EnableScheduling)
            {
                elsa.UseScheduling();
            }

            elsa.UseWorkflowsApi();
        });

        services.AddSingleton<IWorkflowOrchestrator, ElsaWorkflowOrchestrator>();

        return services;
    }

    /// <summary>Mounts the workflow engine and its management API when it is enabled.</summary>
    public static WebApplication UseOptimaFyWorkflows(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<WorkflowOptions>();

        if (!options.Enabled)
        {
            app.Logger.LogDebug("Elsa workflows are disabled; API routes are not mounted");
            return app;
        }

        app.UseWorkflows();

        if (options.ExposeApi)
        {
            app.UseWorkflowsApi();
        }

        return app;
    }
}
