namespace OptimaFY.Core.Persistence;

/// <summary>
/// Local-development convenience: create the service schema on first run instead of waiting for a
/// migration pipeline. Never a substitute for migrations in a deployed environment.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public bool EnsureCreated { get; set; } = true;
}
