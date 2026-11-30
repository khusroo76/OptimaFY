using Microsoft.Extensions.Configuration;

namespace OptimaFY.Core.Workflows;

/// <summary>
/// Resolves where the engine keeps its state. Elsa falls back to its in-memory store when no
/// persistence feature is configured, so a missing connection string produces a host that looks
/// healthy and loses every definition and instance on restart. <see cref="Plan"/> turns that into
/// a startup failure instead.
/// </summary>
public static class WorkflowPersistence
{
    /// <summary>Key of the connection string the runtime identity uses.</summary>
    public const string RuntimeKey = "Workflows";

    /// <summary>Key of the connection string the migration-only identity uses.</summary>
    public const string MigrationKey = "WorkflowsMigrations";

    /// <summary>
    /// Works out which connection strings this host would use, and refuses to continue when
    /// persistence is requested and none is configured.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The engine is enabled with EF persistence and no connection string resolves.
    /// </exception>
    public static WorkflowPersistencePlan Plan(WorkflowOptions options, IConfiguration configuration)
    {
        // Disabled: the no-op orchestrator is registered and nothing connects. In-memory on purpose:
        // nothing is persisted, which is exactly what the flag says, so it never needs a database.
        if (!options.Enabled || !options.UseEntityFrameworkPersistence)
        {
            return new WorkflowPersistencePlan(false, null, null, false);
        }

        var runtime = FirstNonEmpty(
            options.ConnectionString,
            configuration.GetConnectionString(options.ConnectionStringName));

        if (string.IsNullOrWhiteSpace(runtime))
        {
            throw new InvalidOperationException(
                $"Workflows:Enabled is true and Workflows:UseEntityFrameworkPersistence is true, but no workflow " +
                $"database connection string was found. Set ConnectionStrings:{options.ConnectionStringName} " +
                $"(or Workflows:ConnectionString). Elsa would otherwise fall back to its in-memory store and lose " +
                $"every definition and instance on restart - see docs/wiki/06-Workflows-Elsa.md.");
        }

        var migration = FirstNonEmpty(
            options.MigrationConnectionString,
            configuration.GetConnectionString(options.MigrationConnectionStringName));

        return new WorkflowPersistencePlan(true, runtime, migration ?? runtime, migration is null);
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}

/// <summary>
/// The connection strings the engine may use. Migrations need <c>db_ddladmin</c>; the runtime
/// identity must not have it, which is why the two are separate and only
/// <see cref="Active"/> is ever handed to Elsa.
/// </summary>
public sealed record WorkflowPersistencePlan(
    bool UseEntityFrameworkPersistence,
    string? ConnectionString,
    string? MigrationConnectionString,
    bool MigrationConnectionStringIsInferred)
{
    /// <summary>The connection string this process must connect with.</summary>
    public string? Active(bool runMigrations) => runMigrations ? MigrationConnectionString : ConnectionString;
}
