using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;
using OptimaFY.SpokeEngine.Application;
using OptimaFY.SpokeEngine.Persistence;

namespace OptimaFY.SpokeEngine.Messaging;

/// <summary>Receives "run this check" commands from CaseEngine, one per check.</summary>
public sealed class SpokeCommandConsumer : KafkaConsumerBase<SpokeDbContext>
{
    public SpokeCommandConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<SpokeCommandConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Spoke;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.SpokeCommands];

    protected override async Task HandleAsync(
        SpokeDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (envelope.EventType != EventTypes.SpokesStarted)
        {
            return;
        }

        var command = envelope.PayloadAs<SpokeStartCommand>();

        if (command is null || command.CaseId == Guid.Empty)
        {
            return;
        }

        // Same scope (and DbContext) as the inbox row written by the base class.
        var service = ScopedServices.GetRequiredService<SpokeCheckService>();

        await service.StartAsync(command, cancellationToken);
    }
}
