using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.NotificationEngine.Channels;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;
using OptimaFY.NotificationEngine.Rendering;
using OptimaFY.NotificationEngine.Templates;

namespace OptimaFY.NotificationEngine.Application;

/// <summary>
/// Resolves the template for the requested notification type, renders it, persists the message and only then
/// dispatches it. Persisting first means a provider outage leaves an auditable Failed row instead of a lost
/// email, and the outcome is published through the outbox in both cases.
/// </summary>
public sealed class NotificationService
{
    private readonly NotificationDbContext _db;
    private readonly ISystemClock _clock;
    private readonly NotificationChannelRouter _channels;
    private readonly NotificationOptions _options;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        NotificationDbContext db,
        ISystemClock clock,
        NotificationChannelRouter channels,
        IOptions<NotificationOptions> options,
        ILogger<NotificationService> logger)
    {
        _db = db;
        _clock = clock;
        _channels = channels;
        _options = options.Value;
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

        var templateKey = NotificationTemplate.NormalizeKey(command.TemplateKey);

        if (templateKey.Length == 0)
        {
            return Result<NotificationResponse>.Fail(
                AppError.Validation(nameof(command.TemplateKey), "A notification type (template key) is required."));
        }

        if (!Enum.IsDefined(command.Channel))
        {
            return Result<NotificationResponse>.Fail(AppError.Validation(nameof(command.Channel),
                $"Unknown notification channel '{(byte)command.Channel}'; valid values are Email, Sms, InApp and WhatsApp."));
        }

        var now = _clock.UtcNow;
        var locale = NotificationTemplate.NormalizeLocale(command.Locale);

        // Prefer the requested locale, fall back to English: a missing translation must not silence a
        // notification the applicant is waiting for.
        var template = await FindTemplateAsync(templateKey, command.Channel, locale, cancellationToken)
            ?? (locale == NotificationTemplate.DefaultLocale
                ? null
                : await FindTemplateAsync(
                    templateKey, command.Channel, NotificationTemplate.DefaultLocale, cancellationToken));

        var notificationId = Guid.NewGuid();

        if (template is null && string.IsNullOrWhiteSpace(command.Body))
        {
            return await RecordMissingTemplateAsync(command, notificationId, templateKey, locale, now, cancellationToken);
        }

        var rendered = template is not null
            ? Render(template, command, notificationId, templateKey, locale)
            : new RenderedNotification(
                string.IsNullOrWhiteSpace(command.Subject) ? null : command.Subject,
                command.Body!,
                []);

        var message = NotificationMessage.Create(
            notificationId,
            command.CaseId,
            command.RecipientId,
            command.Recipient,
            command.Channel,
            templateKey,
            rendered.Subject,
            rendered.Body,
            now,
            template?.Id,
            SerializeData(CollectData(command, notificationId, templateKey, locale)));

        _db.Messages.Add(message);
        await _db.SaveChangesAsync(cancellationToken);

        await DispatchAsync(message, cancellationToken);

        return Result<NotificationResponse>.Ok(NotificationResponse.From(message));
    }

    public async Task<Result<NotificationResponse>> GetAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default)
    {
        var message = await _db.Messages
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == notificationId, cancellationToken);

        return message is null
            ? Result<NotificationResponse>.Fail(ErrorCodes.NotificationNotFound,
                $"Notification {notificationId} does not exist.")
            : Result<NotificationResponse>.Ok(NotificationResponse.From(message));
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

    /// <summary>
    /// The applicant's notification history: every message addressed to one recipient, newest first.
    /// OptimumCore maps the delivery states before showing them (Sent means delivered).
    /// </summary>
    public async Task<IReadOnlyList<NotificationResponse>> ListForRecipientAsync(
        string recipient,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var normalized = (recipient ?? string.Empty).Trim().ToLowerInvariant();

        if (normalized.Length == 0)
        {
            return [];
        }

        var messages = await _db.Messages
            .AsNoTracking()
            .Where(message => message.Recipient.ToLower() == normalized)
            .OrderByDescending(message => message.CreatedAt)
            .Take(limit is < 1 or > 500 ? 100 : limit)
            .ToArrayAsync(cancellationToken);

        return messages.Select(NotificationResponse.From).ToArray();
    }

    /// <summary>
    /// Retries a failed message. A row that never reached a provider because its template did not exist is
    /// re-rendered from the stored token data; one the provider rejected is simply dispatched again, because
    /// its text was already final.
    /// </summary>
    public async Task<Result<NotificationResponse>> RetryAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default)
    {
        var message = await _db.Messages.FirstOrDefaultAsync(item => item.Id == notificationId, cancellationToken);

        if (message is null)
        {
            return Result<NotificationResponse>.Fail(ErrorCodes.NotificationNotFound,
                $"Notification {notificationId} does not exist.");
        }

        if (!message.CanRetry)
        {
            return Result<NotificationResponse>.Fail(ErrorCodes.NotificationNotRetryable,
                $"Notification {notificationId} is '{message.Status}' and cannot be retried.");
        }

        if (message.TemplateId is null && string.IsNullOrWhiteSpace(message.Body))
        {
            var template = await FindTemplateAsync(
                message.TemplateKey, message.Channel, NotificationTemplate.DefaultLocale, cancellationToken);

            if (template is null)
            {
                message.MarkNotDispatched(
                    $"No active {message.Channel} template '{message.TemplateKey}' ({NotificationTemplate.DefaultLocale}).");

                await _db.SaveChangesAsync(cancellationToken);

                return Result<NotificationResponse>.Fail(ErrorCodes.NotificationTemplateMissing,
                    $"No active {message.Channel} template '{message.TemplateKey}' exists yet; create it and retry.");
            }

            var data = DeserializeData(message.TemplateData);

            foreach (var (token, value) in EngineData(message))
            {
                data.TryAdd(token, value);
            }

            var rendered = NotificationTemplateRenderer.Render(template.Subject, template.Body, data);

            message.ApplyContent(rendered.Subject, rendered.Body, template.Id, _clock.UtcNow);
            message.SetTemplateData(SerializeData(data));
        }

        await DispatchAsync(message, cancellationToken);

        return Result<NotificationResponse>.Ok(NotificationResponse.From(message));
    }

    /// <summary>
    /// No active template and no pre-rendered fallback: the request cannot become a message. The row is still
    /// written (with its data) so the miss is visible and can be retried once the template is created.
    /// </summary>
    private async Task<Result<NotificationResponse>> RecordMissingTemplateAsync(
        NotificationRequestCommand command,
        Guid notificationId,
        string templateKey,
        string locale,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var reason = $"No active {command.Channel} template '{templateKey}' ({locale}).";

        var message = NotificationMessage.Create(
            notificationId,
            command.CaseId,
            command.RecipientId,
            command.Recipient,
            command.Channel,
            templateKey,
            command.Subject,
            string.Empty,
            now,
            null,
            SerializeData(CollectData(command, notificationId, templateKey, locale)));

        message.MarkNotDispatched(reason);
        _db.Messages.Add(message);
        EnqueueOutcome(message, now);

        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogWarning(
            "Notification {NotificationId} for {Template} ({Channel}/{Locale}) was not sent: {Reason}",
            notificationId, templateKey, command.Channel, locale, reason);

        return Result<NotificationResponse>.Fail(ErrorCodes.NotificationTemplateMissing,
            $"{reason} Create the template (or send a pre-rendered body) and retry notification {notificationId}.");
    }

    private Task<NotificationTemplate?> FindTemplateAsync(
        string templateKey,
        NotificationChannel channel,
        string locale,
        CancellationToken cancellationToken) =>
        _db.Templates.FirstOrDefaultAsync(
            template => template.Key == templateKey
                && template.Channel == channel
                && template.Locale == locale
                && template.IsActive,
            cancellationToken);

    /// <summary>
    /// Renders the template. Engine tokens are merged into the caller's data last, so a producer cannot spoof
    /// the recipient, case id or notification id that the rest of the system will see.
    /// </summary>
    private RenderedNotification Render(
        NotificationTemplate template,
        NotificationRequestCommand command,
        Guid notificationId,
        string templateKey,
        string locale)
    {
        var rendered = NotificationTemplateRenderer.Render(
            template.Subject, template.Body, CollectData(command, notificationId, templateKey, locale));

        if (rendered.MissingTokens.Count > 0)
        {
            _logger.LogWarning(
                "Template {Template} ({Channel}/{Locale}) rendered with missing tokens {Tokens}; they were sent as empty text",
                template.Key, template.Channel, template.Locale, string.Join(", ", rendered.MissingTokens));
        }

        return rendered;
    }

    private static Dictionary<string, string?> CollectData(
        NotificationRequestCommand command,
        Guid notificationId,
        string templateKey,
        string locale)
    {
        var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        if (command.Data is not null)
        {
            foreach (var (token, value) in command.Data)
            {
                data[token] = value;
            }
        }

        data[NotificationTokens.CaseId] = command.CaseId?.ToString() ?? string.Empty;
        data[NotificationTokens.Recipient] = command.Recipient;
        data[NotificationTokens.NotificationId] = notificationId.ToString();
        data[NotificationTokens.TemplateKey] = templateKey;
        data[NotificationTokens.Channel] = command.Channel.ToString();
        data[NotificationTokens.Locale] = locale;

        return data;
    }

    private static Dictionary<string, string?> EngineData(NotificationMessage message) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [NotificationTokens.CaseId] = message.CaseId?.ToString() ?? string.Empty,
            [NotificationTokens.Recipient] = message.Recipient,
            [NotificationTokens.NotificationId] = message.Id.ToString(),
            [NotificationTokens.TemplateKey] = message.TemplateKey,
            [NotificationTokens.Channel] = message.Channel.ToString(),
            [NotificationTokens.Locale] = NotificationTemplate.DefaultLocale,
        };

    private static string SerializeData(Dictionary<string, string?> data) => JsonSerializer.Serialize(data);

    private static Dictionary<string, string?> DeserializeData(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string?>>(json)
                ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Hands the message to the channel's transport, records the outcome and publishes it.</summary>
    private async Task DispatchAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var sender = _channels.Resolve(message.Channel);

        if (sender is null)
        {
            message.MarkNotDispatched($"No transport is registered for channel {message.Channel}.");
        }
        else
        {
            try
            {
                var outcome = await sender.SendAsync(message, cancellationToken);
                message.MarkSent(outcome.ProviderMessageId, now);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Dispatching notification {NotificationId} failed", message.Id);
                message.MarkFailed(exception.Message, now, _options.MaxAttempts);
            }
        }

        EnqueueOutcome(message, now);

        await _db.SaveChangesAsync(cancellationToken);
    }

    private void EnqueueOutcome(NotificationMessage message, DateTimeOffset now)
    {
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
                message.LastError,
                message.TemplateId),
            now, EventContext.System, message.CaseId);
    }
}
