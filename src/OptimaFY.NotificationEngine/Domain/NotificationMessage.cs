namespace OptimaFY.NotificationEngine.Domain;

public enum NotificationChannel : byte
{
    Email = 1,
    Sms = 2,
    InApp = 3,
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

    public string Subject { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public NotificationStatus Status { get; private set; } = NotificationStatus.Pending;

    public int Attempts { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public string? ProviderMessageId { get; private set; }

    public string? LastError { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static NotificationMessage Create(
        Guid? caseId,
        string? recipientId,
        string recipient,
        NotificationChannel channel,
        string templateKey,
        string subject,
        string body,
        DateTimeOffset now) => new()
        {
            CaseId = caseId,
            RecipientId = recipientId,
            Recipient = recipient,
            Channel = channel,
            TemplateKey = templateKey,
            Subject = subject,
            Body = body,
            Status = NotificationStatus.Pending,
            CreatedAt = now,
        };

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
