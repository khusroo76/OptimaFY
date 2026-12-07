using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OptimaFY.SpokeEngine.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only: migrations are generated against the local SQL instance without
/// starting the host or reading a user-secrets file.
/// </summary>
public sealed class SpokeDbContextFactory : IDesignTimeDbContextFactory<SpokeDbContext>
{
    private const string DefaultConnectionString =
        "Server=localhost,14334;Database=OptimaFY_SpokeEngine;User Id=sa;Password=OptimaFY!2026;TrustServerCertificate=True;Encrypt=False";

    public SpokeDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__SpokeEngine");

        var options = new DbContextOptionsBuilder<SpokeDbContext>()
            .UseSqlServer(string.IsNullOrWhiteSpace(connectionString) ? DefaultConnectionString : connectionString)
            .Options;

        return new SpokeDbContext(options);
    }
}