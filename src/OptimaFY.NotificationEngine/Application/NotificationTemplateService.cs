using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;
using OptimaFY.NotificationEngine.Rendering;

namespace OptimaFY.NotificationEngine.Application;

/// <summary>
/// Owns the notification catalogue: which types exist, what they say and whether they are live. Sending is
/// <see cref="NotificationService"/>'s job; this service never touches a channel.
/// </summary>
public sealed partial class NotificationTemplateService
{
    [GeneratedRegex(@"^[a-z0-9]+([._-][a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    private readonly NotificationDbContext _db;
    private readonly ISystemClock _clock;

    public NotificationTemplateService(NotificationDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<IReadOnlyList<NotificationTemplateResponse>> ListAsync(
        string? key = null,
        NotificationChannel? channel = null,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Templates.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(key))
        {
            var normalized = NotificationTemplate.NormalizeKey(key);
            query = query.Where(template => template.Key == normalized);
        }

        if (channel is not null)
        {
            query = query.Where(template => template.Channel == channel.Value);
        }

        if (!includeInactive)
        {
            query = query.Where(template => template.IsActive);
        }

        var templates = await query
            .OrderBy(template => template.Key)
            .ThenBy(template => template.Channel)
            .ThenBy(template => template.Locale)
            .ToArrayAsync(cancellationToken);

        return templates.Select(NotificationTemplateResponse.From).ToArray();
    }

    public async Task<Result<NotificationTemplateResponse>> GetAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        var template = await _db.Templates
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == templateId, cancellationToken);

        return template is null
            ? Result<NotificationTemplateResponse>.Fail(ErrorCodes.NotificationTemplateNotFound,
                $"Notification template {templateId} does not exist.")
            : Result<NotificationTemplateResponse>.Ok(NotificationTemplateResponse.From(template));
    }

    public async Task<Result<NotificationTemplateResponse>> CreateAsync(
        NotificationTemplateInput input,
        CancellationToken cancellationToken = default)
    {
        var error = Validate(input, out var key, out var locale, out var subject);

        if (error is not null)
        {
            return Result<NotificationTemplateResponse>.Fail(error);
        }

        var duplicate = await _db.Templates.AnyAsync(
            template => template.Key == key && template.Channel == input.Channel && template.Locale == locale,
            cancellationToken);

        if (duplicate)
        {
            return Result<NotificationTemplateResponse>.Fail(ErrorCodes.NotificationTemplateExists,
                $"A {input.Channel} template for '{key}' ({locale}) already exists; update it instead of creating another.");
        }

        var now = _clock.UtcNow;

        var created = NotificationTemplate.Create(key, input.Channel, subject, input.Body.Trim(), now, locale);

        if (!input.IsActive)
        {
            created.Deactivate(now);
        }

        _db.Templates.Add(created);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<NotificationTemplateResponse>.Ok(NotificationTemplateResponse.From(created));
    }

    /// <summary>
    /// Edits the wording only. Key, channel and locale identify the template callers ask for, so they are
    /// immutable: renaming would silently break every producer that already publishes the old key.
    /// </summary>
    public async Task<Result<NotificationTemplateResponse>> UpdateAsync(
        Guid templateId,
        NotificationTemplateInput input,
        CancellationToken cancellationToken = default)
    {
        var template = await _db.Templates.FirstOrDefaultAsync(item => item.Id == templateId, cancellationToken);

        if (template is null)
        {
            return Result<NotificationTemplateResponse>.Fail(ErrorCodes.NotificationTemplateNotFound,
                $"Notification template {templateId} does not exist.");
        }

        var error = Validate(input, out var key, out var locale, out var subject);

        if (error is not null)
        {
            return Result<NotificationTemplateResponse>.Fail(error);
        }

        if (key != template.Key || input.Channel != template.Channel || locale != template.Locale)
        {
            return Result<NotificationTemplateResponse>.Fail(AppError.Validation(nameof(input.Key),
                $"'{template.Key}' {template.Channel} ({template.Locale}) cannot be renamed to '{key}' " +
                $"{input.Channel} ({locale}); create a new template and deactivate this one."));
        }

        var now = _clock.UtcNow;

        template.Update(subject, input.Body.Trim(), now);

        if (input.IsActive)
        {
            template.Activate(now);
        }
        else
        {
            template.Deactivate(now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<NotificationTemplateResponse>.Ok(NotificationTemplateResponse.From(template));
    }

    public async Task<Result<NotificationTemplateResponse>> SetActiveAsync(
        Guid templateId,
        bool active,
        CancellationToken cancellationToken = default)
    {
        var template = await _db.Templates.FirstOrDefaultAsync(item => item.Id == templateId, cancellationToken);

        if (template is null)
        {
            return Result<NotificationTemplateResponse>.Fail(ErrorCodes.NotificationTemplateNotFound,
                $"Notification template {templateId} does not exist.");
        }

        var now = _clock.UtcNow;

        if (active)
        {
            template.Activate(now);
        }
        else
        {
            template.Deactivate(now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<NotificationTemplateResponse>.Ok(NotificationTemplateResponse.From(template));
    }

    /// <summary>Renders a stored template with the caller's data. Nothing is persisted and nothing is sent.</summary>
    public async Task<Result<NotificationPreviewResponse>> PreviewAsync(
        NotificationPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var key = NotificationTemplate.NormalizeKey(request.TemplateKey);

        if (key.Length == 0)
        {
            return Result<NotificationPreviewResponse>.Fail(
                AppError.Validation(nameof(request.TemplateKey), "A template key is required."));
        }

        var locale = NotificationTemplate.NormalizeLocale(request.Locale);

        var template = await _db.Templates
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.Key == key && item.Channel == request.Channel && item.Locale == locale,
                cancellationToken);

        if (template is null)
        {
            return Result<NotificationPreviewResponse>.Fail(ErrorCodes.NotificationTemplateNotFound,
                $"No {request.Channel} template '{key}' ({locale}) exists.");
        }

        var rendered = NotificationTemplateRenderer.Render(template.Subject, template.Body, request.Data);

        var tokens = NotificationTemplateRenderer.TokensIn(template.Subject)
            .Concat(NotificationTemplateRenderer.TokensIn(template.Body))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return Result<NotificationPreviewResponse>.Ok(new NotificationPreviewResponse(
            template.Id,
            template.Key,
            template.Channel,
            template.Locale,
            tokens,
            rendered.Subject,
            rendered.Body,
            rendered.MissingTokens,
            rendered.Body.Length));
    }

    private static AppError? Validate(
        NotificationTemplateInput input,
        out string key,
        out string locale,
        out string? subject)
    {
        key = NotificationTemplate.NormalizeKey(input.Key);
        locale = NotificationTemplate.NormalizeLocale(input.Locale);
        subject = string.IsNullOrWhiteSpace(input.Subject) ? null : input.Subject.Trim();

        if (key.Length == 0)
        {
            return AppError.Validation(nameof(input.Key), "A template key is required (for example case.submitted).");
        }

        if (key.Length > NotificationTemplate.MaxKeyLength)
        {
            return AppError.Validation(nameof(input.Key),
                $"A template key may not exceed {NotificationTemplate.MaxKeyLength} characters.");
        }

        if (!KeyPattern().IsMatch(key))
        {
            return AppError.Validation(nameof(input.Key),
                "A template key may only contain lower case letters, digits and '.', '-', '_' separators.");
        }

        if (!Enum.IsDefined(input.Channel))
        {
            return AppError.Validation(nameof(input.Channel),
                $"Unknown notification channel '{(byte)input.Channel}'; valid values are Email, Sms and InApp.");
        }

        if (locale.Length > NotificationTemplate.MaxLocaleLength)
        {
            return AppError.Validation(nameof(input.Locale),
                $"A locale may not exceed {NotificationTemplate.MaxLocaleLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(input.Body))
        {
            return AppError.Validation(nameof(input.Body), "A template body is required.");
        }

        if (input.Body.Length > NotificationTemplate.MaxBodyLength)
        {
            return AppError.Validation(nameof(input.Body),
                $"A template body may not exceed {NotificationTemplate.MaxBodyLength} characters.");
        }

        if (input.Channel == NotificationChannel.Sms)
        {
            // SMS has no subject line; dropping it keeps one shape per template instead of two half-filled ones.
            subject = null;
            return null;
        }

        if (subject is null)
        {
            return AppError.Validation(nameof(input.Subject), $"A {input.Channel} template needs a subject.");
        }

        return subject.Length > NotificationTemplate.MaxSubjectLength
            ? AppError.Validation(nameof(input.Subject),
                $"A subject may not exceed {NotificationTemplate.MaxSubjectLength} characters.")
            : null;
    }
}
