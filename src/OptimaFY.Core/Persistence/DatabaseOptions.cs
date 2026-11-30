namespace OptimaFY.Core.Persistence;

/// <summary>
/// Local-development convenience: create the service schema on first run instead of waiting for a
/// migration pipeline. Never a substitute for migrations in a deployed environment.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public bool EnsureCreated { get; set; } = true;

    /// <summary>
    /// Apply the assembly's EF migrations on startup. Takes precedence over
    /// <see cref="EnsureCreated"/>, which never alters an existing database and therefore cannot
    /// deliver a schema change. OptimumCore runs this way from its first release.
    /// </summary>
    public bool Migrate { get; set; }
}
