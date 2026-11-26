using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OptimaFY.InsuffEngine.Application;

namespace OptimaFY.InsuffEngine.Scheduling;

/// <summary>
/// Keeps every insufficiency clock running. Without this loop the remaining time would only move when
/// somebody called the API: a deadline could pass unnoticed and the escalation to QA would be late.
/// The loop is deliberately boring — one scoped pass per interval, exceptions logged and retried.
/// </summary>
public sealed class InsufficiencySweeper : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<InsufficiencySweeper> _logger;
    private readonly TimeSpan _interval;

    public InsufficiencySweeper(
        IServiceScopeFactory scopeFactory,
        ILogger<InsufficiencySweeper> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var configured = configuration
            .GetSection(InsufficiencyOptions.SectionName)
            .GetValue("SweepInterval", TimeSpan.FromMinutes(5));

        _interval = configured <= TimeSpan.Zero ? TimeSpan.FromMinutes(5) : configured;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Insufficiency clock sweep every {Interval}", _interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<InsufficiencyService>();

                var result = await service.SweepAsync(stoppingToken);

                if (result.BandChanges + result.Expired + result.AttemptsDue > 0)
                {
                    _logger.LogInformation(
                        "Insufficiency sweep: {Evaluated} clocks, {Bands} band changes, {Expired} expired, " +
                        "{Due} attempts due",
                        result.Evaluated, result.BandChanges, result.Expired, result.AttemptsDue);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Insufficiency sweep failed; retrying in {Interval}", _interval);
            }

            await Task.Delay(_interval, stoppingToken);
        }
    }
}
