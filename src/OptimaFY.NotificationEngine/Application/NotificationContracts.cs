using OptimaFY.NotificationEngine.Domain;

namespace OptimaFY.NotificationEngine.Application;

/// <summary>
/// Command published by any service on <c>fy.notification.commands</c>. The caller names the notification
/// <em>type</em> (<see cref="TemplateKey"/>) and supplies the data behind it; the engine owns the wording.
/// </summary>
/// <param name="Data">Token values for the template, e.g. <c>referenceNumber</c>, <c>applicantName</c>.</param>
/// <param name="Subject">Pre-rendered fallback, used only when no active template exists (legacy producers).</param>
/// <param name="Body">Pre-rendered fallback, used only when no active template exists (legacy producers).</param>
public sealed record NotificationRequestCommand(
    Guid? CaseId,
    string? RecipientId,
    string Recipient,
    NotificationChannel Channel,
    string TemplateKey,
    Dictionary<string, string?>? Data = null,
    string? Locale = null,
    string? Subject = null,
    string? Body = null);

/// <summary>Published on <c>fy.notification.events</c> after every dispatch attempt.</summary>
public sealed record NotificationEventPayload(
    Guid NotificationId,
    Guid? CaseId,
    string Recipient,
    string TemplateKey,
    NotificationChannel Channel,
    NotificationStatus Status,
    int Attempts,
    string? ProviderMessageId,
    string? Error,
    Guid? TemplateId = null);

public sealed record NotificationResponse(
    Guid Id,
    Guid? CaseId,
    string? RecipientId,
    string Recipient,
    NotificationChannel Channel,
    string TemplateKey,
    Guid? TemplateId,
    string? Subject,
    string Body,
    NotificationStatus Status,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    string? ProviderMessageId,
    string? LastError)
{
    public static NotificationResponse From(NotificationMessage message) => new(
        message.Id,
        message.CaseId,
        message.RecipientId,
        message.Recipient,
        message.Channel,
        message.TemplateKey,
        message.TemplateId,
        message.Subject,
        message.Body,
        message.Status,
        message.Attempts,
        message.CreatedAt,
        message.SentAt,
        message.ProviderMessageId,
        message.LastError);
}
