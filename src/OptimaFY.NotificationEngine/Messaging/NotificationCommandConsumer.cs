using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Messaging;
using OptimaFY.NotificationEngine.Application;
using OptimaFY.NotificationEngine.Persistence;

namespace OptimaFY.NotificationEngine.Messaging;

/// <summary>
/// Turns every <c>notification.requested</c> command into a message; outcomes go back on
/// <c>fy.notification.events</c>. The inbox row, the message and its event share one SaveChanges, so a
/// re-delivered command cannot send twice.
/// </summary>
public sealed class NotificationCommandConsumer : KafkaConsumerBase<NotificationDbContext>
{
    private readonly ILogger<NotificationCommandConsumer> _logger;

    public NotificationCommandConsumer(
        IServiceScopeFactory scopeFactory,
        IEventBus eventBus,
        IOptions<KafkaOptions> kafka,
        ILogger<NotificationCommandConsumer> logger)
        : base(scopeFactory, eventBus, kafka, logger) => _logger = logger;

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

        var service = ScopedServices.GetRequiredService<NotificationService>();
        var result = await service.SendAsync(command, cancellationToken);

        if (result.IsFailure)
        {
            // A missing template is an operational fix, not a transient fault: the row is already written and
            // published as notification.failed, so ack the command instead of parking it on the DLQ.
            _logger.LogWarning(
                "notification.requested for {Template} ({Channel}) to {Recipient} was not sent: {Code} {Message}",
                command.TemplateKey, command.Channel, command.Recipient,
                result.Error?.Code, result.Error?.Message);
        }
    }
}
