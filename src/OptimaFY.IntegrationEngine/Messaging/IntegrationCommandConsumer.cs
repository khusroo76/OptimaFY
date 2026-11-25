using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;
using OptimaFY.IntegrationEngine.Application;
using OptimaFY.IntegrationEngine.Persistence;

namespace OptimaFY.IntegrationEngine.Messaging;

/// <summary>Consumes "hand this case over to CSG" commands from CaseEngine.</summary>
public sealed class IntegrationCommandConsumer : KafkaConsumerBase<IntegrationDbContext>
{
    public IntegrationCommandConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<IntegrationCommandConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Integration;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.IntegrationCommands];

    protected override async Task HandleAsync(
        IntegrationDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (envelope.EventType != EventTypes.IntegrationCsgHandoverRequested)
        {
            return;
        }

        var command = envelope.PayloadAs<CsgHandoverRequestedCommand>();

        if (command is null || command.CaseId == Guid.Empty)
        {
            return;
        }

        var service = ScopedServices.GetRequiredService<HandoverService>();

        await service.HandleRequestAsync(command, cancellationToken);
    }
}
