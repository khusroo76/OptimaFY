using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace OptimaFY.Core.Messaging;

/// <summary>
/// The in-memory bus never leaves the process, so commands addressed to another service are simply
/// dropped. Say so once at startup instead of leaving the caller to discover it as a timeout.
/// </summary>
public sealed class InMemoryBusNotice : IHostedService
{
    private readonly ILogger<InMemoryBusNotice> _logger;

    public InMemoryBusNotice(ILogger<InMemoryBusNotice> logger) => _logger = logger;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogWarning(
            "Messaging is in-process (Kafka:Enabled=false or Messaging:UseInMemory=true): events stay " +
            "inside this process. Enable Kafka for cross-service delivery, or call the owning service " +
            "over HTTP with the internal API key.");

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
