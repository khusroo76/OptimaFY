namespace OptimaFY.Core.Workflows;

/// <summary>
/// Elsa BPM configuration. The engine is optional: with <see cref="Enabled"/> false every service
/// still works because <see cref="WorkflowExtensions"/> registers a no-op orchestrator.
/// </summary>
public sealed class WorkflowOptions
{
    public const string SectionName = "Workflows";

    public bool Enabled { get; set; }

    /// <summary>Elsa persistence database (separate from the service databases).</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Name of the connection string to use when <see cref="ConnectionString"/> is empty.</summary>
    public string ConnectionStringName { get; set; } = "WorkflowDb";

    /// <summary>Elsa keeps definitions and instances in SQL Server when true.</summary>
    public bool UseEntityFrameworkPersistence { get; set; } = true;

    public bool EnableHttpActivities { get; set; } = true;

    public bool EnableScheduling { get; set; } = true;

    public bool ExposeApi { get; set; } = true;

    /// <summary>Auto-register every <c>WorkflowBase</c> in the service assembly.</summary>
    public bool AutoRegisterDefinitions { get; set; } = true;
}

/// <summary>Definition ids shared by the services and the workflow catalogue.</summary>
public static class OptimaFyDefinitions
{
    public const string CaseLifecycle = "optimafy-case-lifecycle";
    public const string InsufficiencyEscalation = "optimafy-insufficiency-escalation";
    public const string CsgHandover = "optimafy-csg-handover";
    public const string QaHandover = "optimafy-qa-handover";
}
