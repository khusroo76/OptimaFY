using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;

namespace OptimaFY.Core.Persistence;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public int BatchSize { get; set; } = 50;

    public int PollIntervalMs { get; set; } = 500;

    public int MaxAttempts { get; set; } = 20;
}

/// <summary>
/// Publishes outbox rows and marks them processed. At-least-once: a crash between publish and
/// commit resends the message, consumers de-duplicate through the inbox.
/// One dispatcher per service database, registered by <see cref="DatabaseExtensions.AddOptimaFyDatabase{TContext}"/>.
/// </summary>
public sealed class OutboxDispatcher<TContext> : BackgroundService
    where TContext : ServiceDbContext
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEventBus _bus;
    private readonly OutboxOptions _options;
    private readonly ILogger<OutboxDispatcher<TContext>> _logger;

    public OutboxDispatcher(
        IServiceScopeFactory scopeFactory,
        IEventBus bus,
        IOptions<OutboxOptions> options,
        ILogger<OutboxDispatcher<TContext>> logger)
    {
        _scopeFactory = scopeFactory;
        _bus = bus;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var dispatched = await DispatchBatchAsync(stoppingToken);

                if (dispatched == 0)
                {
                    await Task.Delay(_options.PollIntervalMs, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Outbox dispatch cycle failed; retrying in 2s");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TContext>();

        var batch = await dbContext.OutboxMessages
            .Where(message => message.ProcessedAt == null && message.Attempts < _options.MaxAttempts)
            .OrderBy(message => message.CreatedAt)
            .Take(_options.BatchSize)
            .ToListAsync(cancellationToken);

        if (batch.Count == 0)
        {
            return 0;
        }

        foreach (var message in batch)
        {
            try
            {
                await _bus.PublishRawAsync(
                    message.Topic,
                    message.Key ?? message.Id.ToString(),
                    message.Payload,
                    new Dictionary<string, string>
                    {
                        ["event-type"] = message.EventType,
                        ["event-id"] = message.Id.ToString(),
                        ["outbox"] = "true",
                    },
                    cancellationToken);

                message.ProcessedAt = DateTimeOffset.UtcNow;
                message.LastError = null;
            }
            catch (Exception exception)
            {
                message.Attempts++;
                message.LastError = exception.Message.Length > 1900 ? exception.Message[..1900] : exception.Message;
                _logger.LogWarning(exception, "Outbox publish failed for {EventType} ({EventId}), attempt {Attempts}",
                    message.EventType, message.Id, message.Attempts);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return batch.Count;
    }
}
