using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OptimaFY.CaseSlaEngine.Application;

namespace OptimaFY.CaseSlaEngine.Scheduling;

/// <summary>
/// Periodic band evaluation. Without it a clock would only move when someone reads it, so a breach
/// could be discovered hours late; the sweep publishes the transition instead.
/// </summary>
public sealed class SlaSweeper : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SlaSweeper> _logger;
    private readonly TimeSpan _interval;

    public SlaSweeper(
        IServiceScopeFactory scopeFactory,
        ILogger<SlaSweeper> logger,
        Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var configured = configuration.GetValue("Sla:SweepInterval", TimeSpan.FromMinutes(5));
        _interval = configured <= TimeSpan.Zero ? TimeSpan.FromMinutes(5) : configured;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<SlaService>();

                var changes = await service.SweepAsync(stoppingToken);

                if (changes > 0)
                {
                    _logger.LogInformation("SLA sweep produced {Changes} band/breach transitions", changes);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "SLA sweep failed; retrying in {Interval}", _interval);
            }

            await Task.Delay(_interval, stoppingToken);
        }
    }
}
