using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OptimaFY.NotificationEngine.Domain;

namespace OptimaFY.NotificationEngine.Channels;

public sealed record SendOutcome(string? ProviderMessageId);

/// <summary>
/// One outbound transport per channel. Replacing the simulated adapter with an SMTP relay, Microsoft Graph
/// or an SMS gateway is a registration change only: the send path resolves a sender by the message channel.
/// </summary>
public interface INotificationSender
{
    NotificationChannel Channel { get; }

    Task<SendOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Writes the message to the log and reports success. Used until the SMTP relay and the SMS gateway
/// credentials are provided; swapping it changes no calling code.
/// </summary>
public sealed class SimulatedNotificationSender : INotificationSender
{
    private readonly ILogger<SimulatedNotificationSender> _logger;

    public SimulatedNotificationSender(
        NotificationChannel channel,
        ILogger<SimulatedNotificationSender> logger)
    {
        Channel = channel;
        _logger = logger;
    }

    public NotificationChannel Channel { get; }

    public Task<SendOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Dispatching {Channel} '{Template}' to {Recipient} (case {CaseId}): {Subject}",
            message.Channel, message.TemplateKey, message.Recipient, message.CaseId, message.Subject);

        return Task.FromResult(new SendOutcome($"sim-{Guid.NewGuid():N}"));
    }
}

/// <summary>
/// Picks the transport for a channel. A channel without a registered sender fails the message (and is
/// published as <c>notification.failed</c>) instead of being silently dropped.
/// </summary>
public sealed class NotificationChannelRouter
{
    private readonly Dictionary<NotificationChannel, INotificationSender> _senders;

    public NotificationChannelRouter(IEnumerable<INotificationSender> senders) =>
        _senders = senders
            .GroupBy(sender => sender.Channel)
            .ToDictionary(group => group.Key, group => group.Last());

    public INotificationSender? Resolve(NotificationChannel channel) =>
        _senders.GetValueOrDefault(channel);

    public IReadOnlyCollection<NotificationChannel> SupportedChannels => _senders.Keys;
}

public static class NotificationChannelExtensions
{
    /// <summary>Registers the simulated transport for every channel the domain knows.</summary>
    public static IServiceCollection AddNotificationChannels(this IServiceCollection services)
    {
        foreach (var channel in Enum.GetValues<NotificationChannel>())
        {
            var configuredChannel = channel;

            services.AddSingleton<INotificationSender>(provider => new SimulatedNotificationSender(
                configuredChannel,
                provider.GetRequiredService<ILogger<SimulatedNotificationSender>>()));
        }

        services.AddSingleton<NotificationChannelRouter>();

        return services;
    }
}
