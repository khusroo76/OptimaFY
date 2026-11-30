using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OptimaFY.OptimumCore.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only: migrations are generated against the local SQL instance without
/// starting the host or reading a user-secrets file.
/// </summary>
public sealed class OptimumCoreDbContextFactory : IDesignTimeDbContextFactory<OptimumCoreDbContext>
{
    private const string DefaultConnectionString =
        "Server=localhost,14334;Database=OptimaFY_OptimumCore;User Id=sa;Password=OptimaFY!2026;TrustServerCertificate=True;Encrypt=False";

    public OptimumCoreDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__OptimumCore");

        var options = new DbContextOptionsBuilder<OptimumCoreDbContext>()
            .UseSqlServer(string.IsNullOrWhiteSpace(connectionString) ? DefaultConnectionString : connectionString)
            .Options;

        return new OptimumCoreDbContext(options);
    }
}
