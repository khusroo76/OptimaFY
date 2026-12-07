using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OptimaFY.CaseEngine.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only: migrations are generated against the local SQL instance without
/// starting the host or reading a user-secrets file.
/// </summary>
public sealed class CaseDbContextFactory : IDesignTimeDbContextFactory<CaseDbContext>
{
    private const string DefaultConnectionString =
        "Server=localhost,14334;Database=OptimaFY_CaseEngine;User Id=sa;Password=OptimaFY!2026;TrustServerCertificate=True;Encrypt=False";

    public CaseDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__CaseEngine");

        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseSqlServer(string.IsNullOrWhiteSpace(connectionString) ? DefaultConnectionString : connectionString)
            .Options;

        return new CaseDbContext(options);
    }
}