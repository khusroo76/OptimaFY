using System.Globalization;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The applicant's four emails, each a command on the notification outbox rather than a direct send: the
/// notification engine owns wording, retries and delivery (P7). Nothing here commits - the caller's
/// <c>SaveChanges</c> writes the outbox row in the same transaction as the change it announces.
/// </summary>
public sealed class ApplicantNotifications
{
    public const string WelcomeTemplate = "auth.applicant-welcome";
    public const string OtpTemplate = "auth.otp";
    public const string TemporaryPasswordTemplate = "auth.temporary-password";
    public const string PasswordChangedTemplate = "auth.password-changed";
    public const string DraftReminderTemplate = "case.draft-reminder";
    public const string InsufficiencyDocumentTemplate = "case.insufficiency-document-uploaded";

    /// <summary>The email channel byte, matching <c>NotificationChannel.Email</c> in the notification engine.</summary>
    private const byte EmailChannel = 1;

    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;

    public ApplicantNotifications(OptimumCoreDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public void Welcome(Applicant applicant, Client client) =>
        Enqueue(applicant, WelcomeTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = applicant.FullName,
            ["customerName"] = client.ClientNameEn,
            ["clientCode"] = client.ClientCode,
        });

    public void OtpIssued(Applicant applicant, string code, int expiresInSeconds, string purpose) =>
        Enqueue(applicant, OtpTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = applicant.FullName,
            ["otpCode"] = code,
            ["expiresInMinutes"] = Math.Max(1, (int)Math.Ceiling(expiresInSeconds / 60.0))
                .ToString(CultureInfo.InvariantCulture),
            ["purpose"] = purpose,
        });

    public void TemporaryPasswordIssued(Applicant applicant, string temporaryPassword) =>
        Enqueue(applicant, TemporaryPasswordTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = applicant.FullName,
            ["email"] = applicant.Email,
            ["temporaryPassword"] = temporaryPassword,
        });

    public void PasswordChanged(Applicant applicant) =>
        Enqueue(applicant, PasswordChangedTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = applicant.FullName,
            ["changedAt"] = _clock.UtcNow.ToString("u", CultureInfo.InvariantCulture),
        });

    /// <summary>The draft reminder: the reference, the package and the deep link the applicant resumes from.</summary>
    public void DraftReminder(Applicant applicant, string draftNumber, string packageCode, string resumeUrl) =>
        Enqueue(applicant, DraftReminderTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = applicant.FullName,
            ["draftNumber"] = draftNumber,
            ["packageCode"] = packageCode,
            ["resumeUrl"] = resumeUrl,
        });

    /// <summary>Confirms an insufficiency document upload to the applicant.</summary>
    public void InsufficiencyDocumentUploaded(Applicant applicant, string referenceNumber, string checkCode) =>
        Enqueue(applicant, InsufficiencyDocumentTemplate, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["applicantName"] = applicant.FullName,
            ["referenceNumber"] = referenceNumber,
            ["checkCode"] = checkCode,
        });

    private void Enqueue(Applicant applicant, string templateKey, Dictionary<string, string?> data) =>
        _db.Enqueue(
            Topics.NotificationCommands,
            EventTypes.NotificationRequested,
            new ApplicantNotificationCommand(
                null, null, applicant.Email, EmailChannel, templateKey, data, null, null, null),
            _clock.UtcNow,
            EventContext.System);

    /// <summary>Mirrors the notification engine's command shape; the outbox is the contract between them.</summary>
    private sealed record ApplicantNotificationCommand(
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
