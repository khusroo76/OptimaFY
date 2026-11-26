using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Time;
using OptimaFY.NotificationEngine.Persistence;

namespace OptimaFY.NotificationEngine.Templates;

/// <summary>Settings for the notification engine (the <c>Notifications</c> configuration section).</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Insert the shipped templates at start-up when they are missing. Edits are never overwritten.</summary>
    public bool SeedTemplates { get; set; } = true;

    /// <summary>Attempts after which a failing message is abandoned instead of retried.</summary>
    public int MaxAttempts { get; set; } = 3;
}

/// <summary>
/// Seeds <see cref="NotificationTemplateCatalog.Defaults"/> once per start. Mirrors the schema initialiser:
/// an unreachable database logs a warning instead of stopping the host (readiness reports it instead).
/// </summary>
internal sealed class NotificationTemplateSeeder : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISystemClock _clock;
    private readonly NotificationOptions _options;
    private readonly ILogger<NotificationTemplateSeeder> _logger;

    public NotificationTemplateSeeder(
        IServiceScopeFactory scopeFactory,
        ISystemClock clock,
        IOptions<NotificationOptions> options,
        ILogger<NotificationTemplateSeeder> logger)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.SeedTemplates)
        {
            _logger.LogInformation("Template seeding is disabled (Notifications:SeedTemplates).");
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();

            var added = await NotificationTemplateCatalog.SeedDefaultsAsync(dbContext, _clock.UtcNow, cancellationToken);

            if (added > 0)
            {
                _logger.LogInformation("Seeded {Count} notification templates", added);
            }
            else
            {
                _logger.LogDebug("Notification templates are already present");
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception,
                "Notification templates could not be seeded; sends will report a missing template until they are created");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
