using System.Reflection;
using Elsa.Extensions;
using Elsa.Persistence.EFCore;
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

        var plan = WorkflowPersistence.Plan(options, configuration);

        // The plan is the record of what this host decided: which login it connects with and whether
        // the engine survives a restart. Startup logging and tests read it rather than re-resolving.
        services.AddSingleton(plan);

        var assembly = definitionAssembly ?? typeof(WorkflowExtensions).Assembly;

        services.AddElsa(elsa =>
        {
            // Null when the engine keeps state in memory: no connection, no migrations.
            var engineConnectionString = plan.UseEntityFrameworkPersistence
                ? plan.Active(options.RunMigrations)
                : null;

            var databaseOptions = new ElsaDbContextOptions
            {
                SchemaName = options.Schema,
                MigrationsHistoryTableName = options.MigrationsHistoryTable,
            };

            elsa.UseWorkflowManagement(management =>
            {
                // Elsa 3.10.2 ships the caching decorators but does not install them. Without UseCache the
                // definition store *is* the persistence store, so every dispatch reads the definition from
                // the database and re-materialises the activity graph, and the definition service has no
                // cache to evict on publish.
                management.UseCache(_ => { });

                if (engineConnectionString is not null)
                {
                    management.UseEntityFrameworkCore(ef =>
                    {
                        ef.UseSqlServer(engineConnectionString, databaseOptions);
                        ef.RunMigrations = options.RunMigrations;
                    });
                }
            });

            elsa.UseWorkflowRuntime(runtime =>
            {
                // CachingTriggerStore: the trigger index is read once and invalidated on publish instead
                // of being queried (and indexed) for every dispatch.
                runtime.UseCache(_ => { });

                if (engineConnectionString is not null)
                {
                    runtime.UseEntityFrameworkCore(ef =>
                    {
                        ef.UseSqlServer(engineConnectionString, databaseOptions);
                        ef.RunMigrations = options.RunMigrations;
                    });
                }

                if (options.AutoRegisterDefinitions)
                {
                    runtime.AddWorkflowsFrom(assembly);
                }
            });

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

        var plan = app.Services.GetRequiredService<WorkflowPersistencePlan>();

        app.Logger.LogInformation(
            "Elsa caches materialised definitions and the trigger index in process memory; a publish evicts " +
            "this process's cache only, so with more than one CaseEngine replica the others keep serving the " +
            "previous version until their own eviction or restart");

        if (!plan.UseEntityFrameworkPersistence)
        {
            app.Logger.LogWarning(
                "Elsa workflows are enabled with UseEntityFrameworkPersistence=false: definitions and instances " +
                "live in memory and are lost when this process stops");
        }
        else if (options.RunMigrations)
        {
            app.Logger.LogWarning(
                "Elsa runs its migrations at startup (Workflows:RunMigrations=true) against schema {Schema} using " +
                "the {ConnectionStringName} connection string; set RunMigrations=false once the schema exists",
                options.Schema,
                WorkflowPersistence.MigrationKey);

            if (plan.MigrationConnectionStringIsInferred)
            {
                app.Logger.LogWarning(
                    "Workflows:RunMigrations is true but ConnectionStrings:{ConnectionStringName} is not set, so " +
                    "migrations run with the runtime identity, which needs db_ddladmin to create the Elsa schema",
                    WorkflowPersistence.MigrationKey);
            }
        }

        app.UseWorkflows();

        if (options.ExposeApi)
        {
            app.UseWorkflowsApi();
        }

        return app;
    }
}
