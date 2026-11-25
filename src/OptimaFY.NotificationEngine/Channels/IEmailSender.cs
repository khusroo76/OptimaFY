using Microsoft.Extensions.Logging;
using OptimaFY.NotificationEngine.Domain;

namespace OptimaFY.NotificationEngine.Channels;

public sealed record EmailOutcome(string? ProviderMessageId);

/// <summary>Channel seam: SMTP/Graph/SMS provider implementations plug in here.</summary>
public interface IEmailSender
{
    Task<EmailOutcome> SendAsync(
        NotificationMessage message,
        CancellationToken cancellationToken);
}

/// <summary>
/// Writes the message to the log and reports success. Used until the SMTP relay and the SMS
/// gateway credentials are provided; swapping it changes no calling code.
/// </summary>
public sealed class LoggingEmailSender : IEmailSender
{
    private readonly ILogger<LoggingEmailSender> _logger;

    public LoggingEmailSender(ILogger<LoggingEmailSender> logger) => _logger = logger;

    public Task<EmailOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Dispatching {Channel} '{Template}' to {Recipient} (case {CaseId}): {Subject}",
            message.Channel, message.TemplateKey, message.Recipient, message.CaseId, message.Subject);

        return Task.FromResult(new EmailOutcome($"sim-{Guid.NewGuid():N}"[..16]));
    }
}
