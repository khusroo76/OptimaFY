namespace OptimaFY.NotificationEngine.Domain;

public enum NotificationChannel : byte
{
    Email = 1,
    Sms = 2,
    InApp = 3,
    WhatsApp = 4,
}

public enum NotificationStatus : byte
{
    Pending = 1,
    Sent = 2,
    Failed = 3,
    Abandoned = 4,
}

/// <summary>
/// Outbox-style record of one message. Every attempt is persisted, so the retry endpoint and the
/// ops report read the same row that the channel wrote.
/// </summary>
public sealed class NotificationMessage
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid? CaseId { get; private set; }

    public string? RecipientId { get; private set; }

    public string Recipient { get; private set; } = string.Empty;

    public NotificationChannel Channel { get; private set; }

    public string TemplateKey { get; private set; } = string.Empty;

    /// <summary>Template the text was rendered from; null when the caller supplied pre-rendered text.</summary>
    public Guid? TemplateId { get; private set; }

    public string? Subject { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public NotificationStatus Status { get; private set; } = NotificationStatus.Pending;

    public int Attempts { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public string? ProviderMessageId { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>
    /// JSON of the token values the text was rendered from. Kept so a retry (and support) can see what was
    /// known at send time instead of guessing from the rendered text.
    /// </summary>
    public string? TemplateData { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static NotificationMessage Create(
        Guid id,
        Guid? caseId,
        string? recipientId,
        string recipient,
        NotificationChannel channel,
        string templateKey,
        string? subject,
        string body,
        DateTimeOffset now,
        Guid? templateId = null,
        string? templateData = null) => new()
        {
            Id = id,
            CaseId = caseId,
            RecipientId = recipientId,
            Recipient = recipient,
            Channel = channel,
            TemplateKey = templateKey,
            TemplateId = templateId,
            Subject = subject,
            Body = body,
            TemplateData = templateData,
            Status = NotificationStatus.Pending,
            CreatedAt = now,
        };

    /// <summary>
    /// Re-renders a message that never reached a provider (its template was missing). Keeps the id, case and
    /// recipient so the retry is the same notification, not a new one.
    /// </summary>
    public void ApplyContent(string? subject, string body, Guid? templateId, DateTimeOffset now)
    {
        Subject = subject;
        Body = body;
        TemplateId = templateId;
        LastError = null;
        Status = NotificationStatus.Pending;
    }

    public void SetTemplateData(string? templateData) => TemplateData = templateData;

    /// <summary>
    /// The message could not be handed to a provider at all (no template, no transport). No attempt is
    /// recorded, so the row stays retryable and the reason stays on the row for an operator.
    /// </summary>
    public void MarkNotDispatched(string reason)
    {
        Status = NotificationStatus.Failed;
        LastError = reason.Length > 2000 ? reason[..2000] : reason;
    }

    public void MarkSent(string? providerMessageId, DateTimeOffset now)
    {
        Status = NotificationStatus.Sent;
        SentAt = now;
        ProviderMessageId = providerMessageId;
        LastError = null;
        Attempts++;
    }

    public void MarkFailed(string error, DateTimeOffset now, int maxAttempts)
    {
        Attempts++;
        LastError = error.Length > 2000 ? error[..2000] : error;
        Status = Attempts >= maxAttempts ? NotificationStatus.Abandoned : NotificationStatus.Failed;
    }

    public bool CanRetry => Status is NotificationStatus.Failed or NotificationStatus.Pending;
}
