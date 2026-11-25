using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace OptimaFY.Core.Persistence;

public static class DbInitializer
{
    /// <summary>
    /// Ensures the service database exists. Applies migrations when the project has them,
    /// otherwise falls back to EnsureCreated (local/demo). Retries while SQL Server warms up.
    /// </summary>
    public static async Task InitializeAsync<TContext>(
        IServiceProvider services,
        ILogger logger,
        int attempts = 12,
        CancellationToken cancellationToken = default)
        where TContext : ServiceDbContext
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                using var scope = services.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<TContext>();

                var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);
                if (pending.Any())
                {
                    await dbContext.Database.MigrateAsync(cancellationToken);
                    logger.LogInformation("{Context}: migrations applied", typeof(TContext).Name);
                }
                else
                {
                    var created = await dbContext.Database.EnsureCreatedAsync(cancellationToken);
                    logger.LogInformation("{Context}: schema {State}", typeof(TContext).Name,
                        created ? "created" : "already present");
                }

                return;
            }
            catch (Exception exception) when (attempt < attempts)
            {
                logger.LogWarning("{Context}: database not ready (attempt {Attempt}/{Attempts}): {Message}",
                    typeof(TContext).Name, attempt, attempts, exception.Message);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(3 * attempt, 15)), cancellationToken);
            }
        }

        throw new InvalidOperationException($"{typeof(TContext).Name}: database could not be initialised.");
    }
}
