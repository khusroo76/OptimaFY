using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Persistence;

namespace OptimaFY.Core.Messaging;

/// <summary>
/// Kafka consumer loop shared by every service. Guarantees: the inbox row and the handler's
/// changes are committed in one SaveChanges, so a re-delivered event is a no-op; failures are
/// retried, then parked on <c>{topic}.dlq</c> and committed so a poison message cannot block
/// the partition.
/// </summary>
public abstract class KafkaConsumerBase<TContext> : BackgroundService
    where TContext : ServiceDbContext
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEventBus _eventBus;
    private readonly KafkaOptions _kafka;
    private readonly ILogger _logger;

    protected KafkaConsumerBase(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger logger)
    {
        _scopeFactory = scopeFactory;
        _eventBus = eventBus;
        _kafka = kafka.Value;
        _logger = logger;
    }

    /// <summary>Consumer group; also the inbox discriminator.</summary>
    protected abstract string ConsumerGroupName { get; }

    protected abstract IReadOnlyCollection<string> SubscribedTopics { get; }

    /// <summary>Mutate the context only; the base class saves and commits.</summary>
    protected abstract Task HandleAsync(
        TContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken);

    /// <summary>Scope of the message currently being handled.</summary>
    private IServiceScope? _currentScope;

    /// <summary>
    /// Application services scoped to the current message. They share the same DbContext as
    /// <c>HandleAsync</c>, so handler writes and the inbox row land in one SaveChanges.
    /// </summary>
    protected IServiceProvider ScopedServices =>
        _currentScope?.ServiceProvider
        ?? throw new InvalidOperationException("ScopedServices is only available while handling a message.");

    protected virtual int MaxAttempts => 3;

    protected virtual AutoOffsetReset OffsetReset => AutoOffsetReset.Latest;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (SubscribedTopics.Count == 0)
        {
            _logger.LogWarning("{Consumer}: no topics subscribed, idle", ConsumerGroupName);
            return;
        }

        var config = new ConsumerConfig
        {
            BootstrapServers = _kafka.BootstrapServers,
            GroupId = ConsumerGroupName,
            ClientId = $"{_kafka.ClientId}-{ConsumerGroupName}",
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            AutoOffsetReset = OffsetReset,
            AllowAutoCreateTopics = false,
            SessionTimeoutMs = 30_000,
            MaxPollIntervalMs = 300_000,
        };

        await Task.Yield();

        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Subscribe(SubscribedTopics);

        _logger.LogInformation("{Consumer}: subscribed to {Topics}", ConsumerGroupName,
            string.Join(", ", SubscribedTopics));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = consumer.Consume(TimeSpan.FromMilliseconds(500));

                if (result?.Message is not null)
                {
                    await ProcessAsync(result, stoppingToken);
                    consumer.StoreOffset(result);
                    consumer.Commit(result);
                }
            }
            catch (ConsumeException exception)
            {
                _logger.LogError(exception, "{Consumer}: consume failed: {Reason}",
                    ConsumerGroupName, exception.Error.Reason);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (KafkaException exception) when (exception.Error.IsFatal)
            {
                _logger.LogCritical(exception, "{Consumer}: fatal Kafka error, consumer stopping",
                    ConsumerGroupName);
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "{Consumer}: unexpected loop error", ConsumerGroupName);
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }

        consumer.Close();
        _logger.LogInformation("{Consumer}: stopped", ConsumerGroupName);
    }

    private async Task ProcessAsync(ConsumeResult<string, string> result, CancellationToken cancellationToken)
    {
        var envelope = EventSerializer.Deserialize(result.Message.Value);

        if (envelope is null)
        {
            _logger.LogError("{Consumer}: empty payload at {Partition}/{Offset}",
                ConsumerGroupName, result.Partition.Value, result.Offset.Value);
            await PublishToDlqAsync(result, "payload could not be deserialized", cancellationToken);
            return;
        }

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                _currentScope = scope;

                var dbContext = scope.ServiceProvider.GetRequiredService<TContext>();

                if (await dbContext.IsProcessedAsync(envelope.EventId, ConsumerGroupName, cancellationToken))
                {
                    _logger.LogDebug("{Consumer}: duplicate {EventType} {EventId} skipped",
                        ConsumerGroupName, envelope.EventType, envelope.EventId);
                    return;
                }

                await HandleAsync(dbContext, envelope, cancellationToken);

                dbContext.MarkProcessed(envelope, ConsumerGroupName, DateTimeOffset.UtcNow);
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException exception) when (IsDuplicate(exception))
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception,
                    "{Consumer}: {EventType} {EventId} failed (attempt {Attempt}/{Max})",
                    ConsumerGroupName, envelope.EventType, envelope.EventId, attempt, MaxAttempts);

                if (attempt == MaxAttempts)
                {
                    await PublishToDlqAsync(result, exception.Message, cancellationToken);
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
            }
        }
    }

    private async Task PublishToDlqAsync(
        ConsumeResult<string, string> result,
        string reason,
        CancellationToken cancellationToken)
    {
        try
        {
            await _eventBus.PublishRawAsync(
                Topics.Dlq(result.Topic),
                result.Message.Key ?? Guid.NewGuid().ToString(),
                result.Message.Value,
                new Dictionary<string, string>
                {
                    ["dlq-reason"] = reason.Length > 500 ? reason[..500] : reason,
                    ["dlq-consumer"] = ConsumerGroupName,
                    ["dlq-original-topic"] = result.Topic,
                    ["dlq-partition"] = result.Partition.Value.ToString(),
                    ["dlq-offset"] = result.Offset.Value.ToString(),
                },
                cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "{Consumer}: could not publish to DLQ for {Topic}",
                ConsumerGroupName, result.Topic);
        }
    }

    /// <summary>Two consumers of one group can overlap; the inbox primary key then rejects the loser.</summary>
    private static bool IsDuplicate(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("PRIMARY KEY", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;
}
