using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.NotificationEngine.Channels;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;

namespace OptimaFY.NotificationEngine.Application;

/// <summary>
/// Persists every message before dispatching it, so a provider outage leaves an auditable Failed row
/// instead of a lost email. The result (sent/failed) is published through the outbox.
/// </summary>
public sealed class NotificationService
{
    private const int MaxAttempts = 3;

    private readonly NotificationDbContext _db;
    private readonly ISystemClock _clock;
    private readonly IEmailSender _sender;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        NotificationDbContext db,
        ISystemClock clock,
        IEmailSender sender,
        ILogger<NotificationService> logger)
    {
        _db = db;
        _clock = clock;
        _sender = sender;
        _logger = logger;
    }

    public async Task<Result<NotificationResponse>> SendAsync(
        NotificationRequestCommand command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command.Recipient))
        {
            return Result<NotificationResponse>.Fail(
                AppError.Validation(nameof(command.Recipient), "A recipient is required."));
        }

        var now = _clock.UtcNow;

        var message = NotificationMessage.Create(
            command.CaseId,
            command.RecipientId,
            command.Recipient,
            command.Channel,
            command.TemplateKey,
            command.Subject,
            command.Body,
            now);

        _db.Messages.Add(message);
        await _db.SaveChangesAsync(cancellationToken);

        await DispatchAsync(message, cancellationToken);

        return Result<NotificationResponse>.Ok(NotificationResponse.From(message));
    }

    public async Task<Result<NotificationResponse>> RetryAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default)
    {
        var message = await _db.Messages.FirstOrDefaultAsync(item => item.Id == notificationId, cancellationToken);

        if (message is null)
        {
            return Result<NotificationResponse>.Fail(ErrorCodes.NotFound,
                $"Notification {notificationId} does not exist.");
        }

        if (!message.CanRetry)
        {
            return Result<NotificationResponse>.Fail(ErrorCodes.Conflict,
                $"Notification {notificationId} is '{message.Status}' and cannot be retried.");
        }

        await DispatchAsync(message, cancellationToken);

        return Result<NotificationResponse>.Ok(NotificationResponse.From(message));
    }

    public async Task<IReadOnlyList<NotificationResponse>> ListForCaseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var messages = await _db.Messages
            .AsNoTracking()
            .Where(message => message.CaseId == caseId)
            .OrderByDescending(message => message.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return messages.Select(NotificationResponse.From).ToArray();
    }

    private async Task DispatchAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;

        try
        {
            var outcome = await _sender.SendAsync(message, cancellationToken);
            message.MarkSent(outcome.ProviderMessageId, now);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Dispatching notification {NotificationId} failed", message.Id);
            message.MarkFailed(exception.Message, now, MaxAttempts);
        }

        var eventType = message.Status == NotificationStatus.Sent
            ? EventTypes.NotificationSent
            : EventTypes.NotificationFailed;

        _db.Enqueue(Topics.NotificationEvents, eventType,
            new NotificationEventPayload(
                message.Id,
                message.CaseId,
                message.Recipient,
                message.TemplateKey,
                message.Channel,
                message.Status,
                message.Attempts,
                message.ProviderMessageId,
                message.LastError),
            now, EventContext.System, message.CaseId);

        await _db.SaveChangesAsync(cancellationToken);
    }
}
