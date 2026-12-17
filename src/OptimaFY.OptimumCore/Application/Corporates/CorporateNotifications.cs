using System.Globalization;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>
/// The corporate portal's emails, each a command on the notification outbox rather than a direct send: the
/// notification engine owns wording, retries and delivery. Nothing here commits - the caller's
/// <c>SaveChanges</c> writes the outbox row in the same transaction as the change it announces.
/// </summary>
public sealed class CorporateNotifications
{
    /// <summary>
    /// The corporate portal's one-time-code template (roadmap item 19, slice 9): worded for a
    /// business-partner account rather than the applicant one, so a PRO is never addressed as an applicant.
    /// </summary>
    public const string OtpTemplate = "corporate.auth.otp";

    /// <summary>Sent after a corporate password is replaced, so a takeover is noticed by the mailbox owner.</summary>
    public const string PasswordChangedTemplate = "corporate.auth.password-changed";

    /// <summary>
    /// Confirms a document a corporate user attached to an open insufficiency on the applicant's behalf
    /// (slice 10). Worded for the PRO who uploaded it, never as if the applicant had done it.
    /// </summary>
    public const string InsufficiencyDocumentTemplate = "corporate.case.insufficiency-document-uploaded";

    /// <summary>The email channel byte, matching <c>NotificationChannel.Email</c> in the notification engine.</summary>
    private const byte EmailChannel = 1;

    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;

    public CorporateNotifications(OptimumCoreDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public void OtpIssued(Pro user, string code, int expiresInSeconds, string purpose) =>
        Enqueue(user, OtpTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = user.FullName,
            ["otpCode"] = code,
            ["expiresInMinutes"] = Math.Max(1, (int)Math.Ceiling(expiresInSeconds / 60.0))
                .ToString(CultureInfo.InvariantCulture),
            ["purpose"] = purpose,
        });

    /// <summary>Announces the replacement of the password; the shared template's greeting slot is the user's name.</summary>
    public void PasswordChanged(Pro user) =>
        Enqueue(user, PasswordChangedTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = user.FullName,
            ["changedAt"] = _clock.UtcNow.ToString("u", CultureInfo.InvariantCulture),
        });

    /// <summary>Confirms an insufficiency document the corporate user uploaded on the applicant's behalf.</summary>
    public void InsufficiencyDocumentUploaded(Pro user, string referenceNumber, string checkCode) =>
        Enqueue(user, InsufficiencyDocumentTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = user.FullName,
            ["referenceNumber"] = referenceNumber,
            ["checkCode"] = checkCode,
        });

    private void Enqueue(Pro user, string templateKey, Dictionary<string, string?> data) =>
        _db.Enqueue(
            Topics.NotificationCommands,
            EventTypes.NotificationRequested,
            new CorporateNotificationCommand(
                null,
                null,
                user.Email,
                EmailChannel,
                templateKey,
                data,
                null,
                null,
                null),
            _clock.UtcNow,
            EventContext.System);

    /// <summary>Mirrors the notification engine's command shape; the outbox is the contract between them.</summary>
    private sealed record CorporateNotificationCommand(
        Guid? CaseId,
        string? RecipientId,
        string Recipient,
        byte Channel,
        string TemplateKey,
        Dictionary<string, string?>? Data = null,
        string? Locale = null,
        string? Subject = null,
        string? Body = null);
}
