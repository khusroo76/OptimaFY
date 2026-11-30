using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OptimaFY.Core.Persistence;

public static class DatabaseExtensions
{
    /// <summary>
    /// Registers a service-owned database. One database per service: the connection string is
    /// resolved by the caller (config or environment) and migrations live in the service assembly.
    /// </summary>
    public static IServiceCollection AddOptimaFyDatabase<TContext>(
        this IServiceCollection services,
        string connectionString,
        string? migrationsAssembly = null,
        int maxRetries = 5)
        where TContext : ServiceDbContext
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"{typeof(TContext).Name}: connection string is not configured.");
        }

        services.AddDbContext<TContext>((_, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.EnableRetryOnFailure(maxRetries, TimeSpan.FromSeconds(10), null);

                if (!string.IsNullOrWhiteSpace(migrationsAssembly))
                {
                    sql.MigrationsAssembly(migrationsAssembly);
                }
            });
        });

        // Schema first: the outbox dispatcher polls its table on start-up, so the initializer must
        // have had the chance to migrate or create the database before it connects.
        services.AddOptions<DatabaseOptions>()
            .Configure<IConfiguration>((options, configuration) =>
                configuration.GetSection(DatabaseOptions.SectionName).Bind(options));

        services.AddHostedService<DatabaseInitializer<TContext>>();
        services.AddHostedService<OutboxDispatcher<TContext>>();

        services.AddHealthChecks()
            .AddDbContextCheck<TContext>("database", HealthStatus.Unhealthy, ["ready"]);

        return services;
    }

    /// <summary>Connection string helper: environment variable wins over configuration.</summary>
    public static string RequireConnectionString(this IConfiguration configuration, string name)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable($"ConnectionStrings__{name}");

        var connectionString = !string.IsNullOrWhiteSpace(fromEnvironment)
            ? fromEnvironment
            : configuration.GetConnectionString(name);

        return string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException(
                $"ConnectionStrings:{name} is not configured (set ConnectionStrings__{name} in the environment).")
            : connectionString;
    }
}

/// <summary>
/// Creates the service schema when <see cref="DatabaseOptions.EnsureCreated"/> is set. Failures are
/// logged, never fatal: a service must still start (and report unhealthy) when SQL is unavailable.
/// </summary>
internal sealed class DatabaseInitializer<TContext> : IHostedService
    where TContext : ServiceDbContext
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DatabaseOptions _options;
    private readonly ILogger<DatabaseInitializer<TContext>> _logger;

    public DatabaseInitializer(
        IServiceScopeFactory scopeFactory,
        IOptions<DatabaseOptions> options,
        ILogger<DatabaseInitializer<TContext>> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Migrate && !_options.EnsureCreated)
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TContext>();

            if (_options.Migrate)
            {
                await dbContext.Database.MigrateAsync(cancellationToken);

                _logger.LogInformation("{Context}: migrations applied", typeof(TContext).Name);
                return;
            }

            await dbContext.Database.EnsureCreatedAsync(cancellationToken);

            _logger.LogInformation("{Context}: schema ensured", typeof(TContext).Name);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception,
                "{Context}: schema could not be created; /health/ready will report the failure",
                typeof(TContext).Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
