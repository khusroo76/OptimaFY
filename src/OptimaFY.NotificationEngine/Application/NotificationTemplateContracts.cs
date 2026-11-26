using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Rendering;

namespace OptimaFY.NotificationEngine.Application;

/// <summary>Create/update payload for a notification type. Key, channel and locale are normalized by the service.</summary>
public sealed record NotificationTemplateInput(
    string Key,
    NotificationChannel Channel,
    string? Subject,
    string Body,
    string? Locale = null,
    bool IsActive = true);

/// <summary>Preview request: render a stored template with sample data without creating a notification.</summary>
public sealed record NotificationPreviewRequest(
    string TemplateKey,
    NotificationChannel Channel = NotificationChannel.Email,
    string? Locale = null,
    Dictionary<string, string?>? Data = null);

public sealed record NotificationTemplateResponse(
    Guid Id,
    string Key,
    NotificationChannel Channel,
    string Locale,
    string? Subject,
    string Body,
    bool IsActive,
    IReadOnlyList<string> Tokens,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static NotificationTemplateResponse From(NotificationTemplate template) => new(
        template.Id,
        template.Key,
        template.Channel,
        template.Locale,
        template.Subject,
        template.Body,
        template.IsActive,
        TokensOf(template),
        template.CreatedAt,
        template.UpdatedAt);

    private static IReadOnlyList<string> TokensOf(NotificationTemplate template) =>
        NotificationTemplateRenderer.TokensIn(template.Subject)
            .Concat(NotificationTemplateRenderer.TokensIn(template.Body))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}

/// <summary>
/// A template rendered with the supplied data. <paramref name="MissingTokens"/> lists placeholders nobody
/// filled — they render as empty text, so a preview shows exactly what the recipient would receive.
/// </summary>
public sealed record NotificationPreviewResponse(
    Guid TemplateId,
    string TemplateKey,
    NotificationChannel Channel,
    string Locale,
    IReadOnlyList<string> Tokens,
    string? Subject,
    string Body,
    IReadOnlyList<string> MissingTokens,
    int Length);
