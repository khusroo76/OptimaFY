namespace OptimaFY.NotificationEngine.Domain;

/// <summary>
/// A notification <em>type</em>: the shape of one message, addressed by <see cref="Key"/>. Several rows
/// may share a key when they differ by channel (email vs SMS) or locale, and the send path picks the
/// exact match for the request.
/// </summary>
/// <remarks>
/// The body is tokenised plain text (<c>{{referenceNumber}}</c>) and is rendered when a notification is
/// created, never before: the stored message then holds exactly what the recipient received, and editing
/// a template never rewrites history.
/// </remarks>
public sealed class NotificationTemplate
{
    public const int MaxKeyLength = 100;

    public const int MaxSubjectLength = 300;

    public const int MaxBodyLength = 8000;

    public const int MaxLocaleLength = 10;

    public const string DefaultLocale = "en";

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Stable notification type, e.g. <c>case.submitted</c>; callers branch on this, never on text.</summary>
    public string Key { get; private set; } = string.Empty;

    public NotificationChannel Channel { get; private set; }

    public string Locale { get; private set; } = DefaultLocale;

    /// <summary>Null for SMS, which has no subject line.</summary>
    public string? Subject { get; private set; }

    public string Body { get; private set; } = string.Empty;

    public bool IsActive { get; private set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static NotificationTemplate Create(
        string key,
        NotificationChannel channel,
        string? subject,
        string body,
        DateTimeOffset now,
        string? locale = null) => new()
        {
            Key = NormalizeKey(key),
            Channel = channel,
            Locale = NormalizeLocale(locale),
            Subject = string.IsNullOrWhiteSpace(subject) ? null : subject.Trim(),
            Body = body,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>Keys are compared lower-cased and trimmed, so a caller's <c>Case.Submitted</c> still resolves.</summary>
    public static string NormalizeKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? string.Empty : key.Trim().ToLowerInvariant();

    public static string NormalizeLocale(string? locale) =>
        string.IsNullOrWhiteSpace(locale) ? DefaultLocale : locale.Trim().ToLowerInvariant();

    public void Update(string? subject, string body, DateTimeOffset now)
    {
        Subject = string.IsNullOrWhiteSpace(subject) ? null : subject;
        Body = body;
        UpdatedAt = now;
    }

    public void Activate(DateTimeOffset now)
    {
        IsActive = true;
        UpdatedAt = now;
    }

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        UpdatedAt = now;
    }
}
