using System.Text;
using System.Text.RegularExpressions;

namespace OptimaFY.NotificationEngine.Rendering;

/// <summary>
/// Tokens the engine fills in itself. Callers add their own on top (see each template's body), but these
/// are always available and cannot be overridden by a caller.
/// </summary>
public static class NotificationTokens
{
    public const string CaseId = "caseId";

    public const string Recipient = "recipient";

    public const string NotificationId = "notificationId";

    public const string TemplateKey = "templateKey";

    public const string Channel = "channel";

    public const string Locale = "locale";
}

/// <summary>Result of rendering one template: what will be sent, plus the tokens nobody supplied.</summary>
public sealed record RenderedNotification(
    string? Subject,
    string Body,
    IReadOnlyList<string> MissingTokens);

/// <summary>
/// Replaces <c>{{token}}</c> placeholders in a template. Deliberately dumb: no conditionals, no loops, no
/// HTML escaping — a notification that needs logic belongs in the caller, which knows the case.
/// </summary>
public static partial class NotificationTemplateRenderer
{
    [GeneratedRegex(@"\{\{\s*(?<token>[A-Za-z0-9_.\-]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    /// <summary>Placeholder names used by a template, in order of first appearance, deduplicated.</summary>
    public static IReadOnlyList<string> TokensIn(string? template)
    {
        if (string.IsNullOrEmpty(template))
        {
            return [];
        }

        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in TokenPattern().Matches(template))
        {
            var token = match.Groups["token"].Value;

            if (seen.Add(token))
            {
                tokens.Add(token);
            }
        }

        return tokens;
    }

    public static RenderedNotification Render(
        string? subjectTemplate,
        string bodyTemplate,
        IReadOnlyDictionary<string, string?>? data)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (data is not null)
        {
            foreach (var pair in data)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key))
                {
                    values[pair.Key] = pair.Value;
                }
            }
        }

        string? subject = string.IsNullOrWhiteSpace(subjectTemplate)
            ? null
            : Substitute(subjectTemplate, values, missing, seen);

        var body = Substitute(bodyTemplate, values, missing, seen);

        return new RenderedNotification(subject, body, missing);
    }

    /// <summary>
    /// Unknown tokens are blanked rather than left visible, and reported so the caller can log them: an
    /// applicant must never receive the literal <c>{{referenceNumber}}</c>.
    /// </summary>
    private static string Substitute(
        string template,
        IReadOnlyDictionary<string, string?> values,
        List<string> missing,
        HashSet<string> seen)
    {
        return TokenPattern().Replace(template, match =>
        {
            var token = match.Groups["token"].Value;

            if (values.TryGetValue(token, out var value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }

            if (seen.Add(token))
            {
                missing.Add(token);
            }

            return string.Empty;
        });
    }

    /// <summary>Human-readable dump of a rendered message, used by the preview endpoint and its tests.</summary>
    public static string Describe(RenderedNotification rendered)
    {
        var builder = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(rendered.Subject))
        {
            builder.AppendLine($"Subject: {rendered.Subject}");
            builder.AppendLine();
        }

        builder.Append(rendered.Body);

        return builder.ToString();
    }
}
