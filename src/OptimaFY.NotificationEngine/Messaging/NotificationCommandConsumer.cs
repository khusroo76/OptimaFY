using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;
using OptimaFY.NotificationEngine.Application;
using OptimaFY.NotificationEngine.Persistence;

namespace OptimaFY.NotificationEngine.Messaging;

/// <summary>Sends every notification.requested command; outcomes go back on fy.notification.events.</summary>
public sealed class NotificationCommandConsumer : KafkaConsumerBase<NotificationDbContext>
{
    public NotificationCommandConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<NotificationCommandConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger)
    {
    }

    protected override string ConsumerGroupName => ConsumerGroups.Notification;

    protected override IReadOnlyCollection<string> SubscribedTopics => [Topics.NotificationCommands];

    protected override async Task HandleAsync(
        NotificationDbContext dbContext,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (envelope.EventType != EventTypes.NotificationRequested)
        {
            return;
        }

        var command = envelope.PayloadAs<NotificationRequestCommand>();

        if (command is null)
        {
            return;
        }

        // Same scope as the inbox row: the message row, its event and the inbox entry commit together.
        var service = ScopedServices.GetRequiredService<NotificationService>();

        await service.SendAsync(command, cancellationToken);
    }
}
