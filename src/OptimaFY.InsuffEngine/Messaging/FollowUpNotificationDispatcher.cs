using System.Globalization;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Messaging;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Persistence;

namespace OptimaFY.InsuffEngine.Messaging;

/// <summary>
/// Mirror of NotificationEngine's <c>NotificationRequestCommand</c> (same JSON shape, no shared assembly).
/// The caller names the notification <em>type</em>; the communication module owns the wording, the
/// templates and the transport for email, SMS and WhatsApp.
/// </summary>
/// <param name="Channel">1 = Email, 2 = SMS, 3 = InApp, 4 = WhatsApp (the NotificationChannel values).</param>
public sealed record NotificationRequestCommand(
    Guid? CaseId,
    string? RecipientId,
    string Recipient,
    byte Channel,
    string TemplateKey,
    Dictionary<string, string?>? Data = null,
    string? Locale = null,
    string? Subject = null,
    string? Body = null);

/// <summary>
/// The bridge between the follow-up plan and the Communication module (BRD §6.3 / §8). It writes
/// <c>notification.requested</c> commands into the outbox, so a follow-up is dispatched in the same
/// transaction that records the plan — there is no window in which an attempt exists but was never sent.
/// </summary>
public sealed class FollowUpNotificationDispatcher
{
    public const byte EmailChannel = 1;

    public const byte SmsChannel = 2;

    public const byte WhatsAppChannel = 4;

    public const string RaisedTemplate = "case.insufficiency-raised";

    public const string CorrectionsRejectedTemplate = "case.corrections-rejected";

    public const string WindowExpiredTemplate = "insuff.window-expired";

    private readonly InsuffDbContext _db;

    public FollowUpNotificationDispatcher(InsuffDbContext db) => _db = db;

    public static string AttemptTemplate(int attemptNumber) => $"insufficiency.attempt-{attemptNumber}";

    public static byte ChannelByte(AttemptChannel channel) => channel switch
    {
        AttemptChannel.Email => EmailChannel,
        AttemptChannel.Sms => SmsChannel,
        AttemptChannel.WhatsApp => WhatsAppChannel,
        _ => EmailChannel,
    };

    /// <summary>BRD §8: an insufficiency is announced to the applicant by email <em>and</em> SMS.</summary>
    public int DispatchRaised(Insufficiency insufficiency, DateTimeOffset now)
    {
        var contact = insufficiency.Contact;
        var data = Data(insufficiency);

        var sent = 0;

        if (!string.IsNullOrWhiteSpace(contact.Email))
        {
            Enqueue(insufficiency, contact.Email, EmailChannel, RaisedTemplate, data, now);
            sent++;
        }

        if (!string.IsNullOrWhiteSpace(contact.Phone))
        {
            Enqueue(insufficiency, contact.Phone, SmsChannel, RaisedTemplate, data, now);
            sent++;
        }

        return sent;
    }

    /// <summary>
    /// Sends one planned follow-up. Returns <c>false</c> when the step is a call (an IMT agent makes it) or
    /// when there is no address/number to send to — the caller then leaves the attempt on the worklist
    /// instead of pretending the applicant was contacted.
    /// </summary>
    public bool DispatchAttempt(Insufficiency insufficiency, int attemptNumber, DateTimeOffset now)
    {
        var plan = InsufficiencyPlan.For(attemptNumber, insufficiency.FollowUpChannels);

        if (!plan.Channel.IsMessage())
        {
            return false;
        }

        var recipient = insufficiency.Contact.For(plan.Channel);

        if (string.IsNullOrWhiteSpace(recipient))
        {
            return false;
        }

        Enqueue(
            insufficiency,
            recipient,
            ChannelByte(plan.Channel),
            AttemptTemplate(attemptNumber),
            Data(insufficiency, attemptNumber),
            now);

        return true;
    }

    /// <summary>BRD §8: rejected corrections go back to the applicant by email and SMS.</summary>
    public int DispatchCorrectionsRejected(Insufficiency insufficiency, string? reason, DateTimeOffset now)
    {
        var contact = insufficiency.Contact;
        var data = Data(insufficiency);

        if (!string.IsNullOrWhiteSpace(reason))
        {
            data["reason"] = reason;
        }

        var sent = 0;

        if (!string.IsNullOrWhiteSpace(contact.Email))
        {
            Enqueue(insufficiency, contact.Email, EmailChannel, CorrectionsRejectedTemplate, data, now);
            sent++;
        }

        if (!string.IsNullOrWhiteSpace(contact.Phone))
        {
            Enqueue(insufficiency, contact.Phone, SmsChannel, CorrectionsRejectedTemplate, data, now);
            sent++;
        }

        return sent;
    }

    /// <summary>BRD §8/§6.5: the window expired, so the team leader hears about it on IMS.</summary>
    public bool DispatchWindowExpired(Insufficiency insufficiency, string? escalationRecipient, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(escalationRecipient))
        {
            return false;
        }

        Enqueue(
            insufficiency,
            escalationRecipient,
            EmailChannel,
            WindowExpiredTemplate,
            Data(insufficiency),
            now);

        return true;
    }


    private void Enqueue(
        Insufficiency insufficiency,
        string recipient,
        byte channel,
        string templateKey,
        Dictionary<string, string?> data,
        DateTimeOffset now) =>
        _db.Enqueue(
            Topics.NotificationCommands,
            EventTypes.NotificationRequested,
            new NotificationRequestCommand(
                insufficiency.CaseId,
                null,
                recipient,
                channel,
                templateKey,
                data,
                insufficiency.Locale),
            now,
            EventContext.System,
            insufficiency.CaseId);

    /// <summary>The facts every template may quote; the communication engine adds its own tokens on top.</summary>
    private static Dictionary<string, string?> Data(Insufficiency insufficiency, int? attemptNumber = null)
    {
        var due = insufficiency.WindowEndsAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

        var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["referenceNumber"] = insufficiency.ReferenceNumber,
            ["applicantName"] = insufficiency.ApplicantName ?? insufficiency.ReferenceNumber,
            ["missingItems"] = insufficiency.Reason,
            ["reason"] = insufficiency.Reason,
            ["dueAt"] = due,
            ["windowEndsAt"] = due,
            ["attemptsRemaining"] = insufficiency.AttemptsRemaining.ToString(CultureInfo.InvariantCulture),
            ["customerId"] = insufficiency.CustomerId ?? string.Empty,
            ["evidenceRequested"] = "true",
        };

        if (attemptNumber is { } number)
        {
            var plan = InsufficiencyPlan.For(number, insufficiency.FollowUpChannels);

            data["attemptNumber"] = number.ToString(CultureInfo.InvariantCulture);
            data["contactChannel"] = plan.Channel.ToString();
        }

        return data;
    }
}