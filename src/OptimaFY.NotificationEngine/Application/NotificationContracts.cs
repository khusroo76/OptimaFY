using OptimaFY.NotificationEngine.Domain;

namespace OptimaFY.NotificationEngine.Application;

/// <summary>Command published by any service on fy.notification.commands.</summary>
public sealed record NotificationRequestCommand(
    Guid? CaseId,
    string? RecipientId,
    string Recipient,
    NotificationChannel Channel,
    string TemplateKey,
    string Subject,
    string Body);

/// <summary>Published on fy.notification.events.</summary>
public sealed record NotificationEventPayload(
    Guid NotificationId,
    Guid? CaseId,
    string Recipient,
    string TemplateKey,
    NotificationChannel Channel,
    NotificationStatus Status,
    int Attempts,
    string? ProviderMessageId,
    string? Error);

public sealed record NotificationResponse(
    Guid Id,
    Guid? CaseId,
    string Recipient,
    NotificationChannel Channel,
    string TemplateKey,
    string Subject,
    NotificationStatus Status,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    string? ProviderMessageId,
    string? LastError)
{
    public static NotificationResponse From(NotificationMessage message) => new(
        message.Id, message.CaseId, message.Recipient, message.Channel, message.TemplateKey,
        message.Subject, message.Status, message.Attempts, message.CreatedAt, message.SentAt,
        message.ProviderMessageId, message.LastError);
}
