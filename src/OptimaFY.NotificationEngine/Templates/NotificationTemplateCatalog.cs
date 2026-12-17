using Microsoft.EntityFrameworkCore;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;
using OptimaFY.NotificationEngine.Rendering;

namespace OptimaFY.NotificationEngine.Templates;

/// <summary>One shipped notification type, identified by (key, channel, locale).</summary>
public sealed record NotificationTemplateDefinition(
    string Key,
    NotificationChannel Channel,
    string? Subject,
    string Body,
    string Locale = NotificationTemplate.DefaultLocale);

/// <summary>
/// The types a fresh deployment starts with — the lifecycle points the engines actually announce. They are
/// seed data, not contracts: operators edit them through <c>/api/notification-templates</c>, and seeding
/// never overwrites a row that already exists.
/// </summary>
public static class NotificationTemplateCatalog
{
    public static IReadOnlyList<NotificationTemplateDefinition> Defaults { get; } =
    [
        // applicant-facing: acknowledgement of the submission
        new("case.submitted", NotificationChannel.Email,
            "OptimaFY: we received case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            Thank you for submitting case {{referenceNumber}} on {{submittedAt}}.

            Our validation team will check your education, employment and certification records and will
            contact you if anything is missing.

            You can follow the progress of your case in the IMS portal.
            """),

        new("case.submitted", NotificationChannel.Sms,
            null,
            "OptimaFY: case {{referenceNumber}} received. We will contact you if any document is missing."),

        // agent-facing: the case landed in someone's queue
        new("case.assigned", NotificationChannel.Email,
            "OptimaFY: case {{referenceNumber}} is assigned to you",
            """
            Hello {{agentName}},

            Case {{referenceNumber}} has been assigned to you and is due on {{dueAt}}.

            Open it in the IMS portal to review the submitted documents and start the spoke checks.
            """),

        new("case.checks-started", NotificationChannel.Email,
            "OptimaFY: checks started for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            We have started the following checks for case {{referenceNumber}}: {{checks}}.

            Each check can take a few working days. We will contact you if we need anything from you.
            """),

        // the 1..N intake: what was received, and what it costs
        new("case.intake-received", NotificationChannel.Email,
            "OptimaFY: we received case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            We have received case {{referenceNumber}} under package {{packageCode}} on {{caseDate}} and
            started the following checks: {{checks}}.

            The quoted total for this case is {{quoteTotal}} {{currency}}. We will contact you if we need
            anything further, and you can follow the progress of your case in the IMS portal.
            """),

        new("case.intake-received", NotificationChannel.Sms,
            null,
            "OptimaFY: case {{referenceNumber}} received ({{packageCode}}). We will contact you if anything is missing."),

        // sent when an intake is refused before a case exists (unknown client, unready client, bad document)
        new("case.intake-rejected", NotificationChannel.Email,
            "OptimaFY: your submission could not be accepted",
            """
            Dear {{applicantName}},

            We could not accept your submission for {{clientCode}}: {{reason}}

            Please correct the details and submit again, or contact your key account manager.
            """),

        // the insufficiency loop: raised, then the attempt plan from the BRD
        new("case.insufficiency-raised", NotificationChannel.Email,
            "OptimaFY: action required on case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            Case {{referenceNumber}} cannot proceed until we receive:

            {{missingItems}}

            Please reply before {{dueAt}}. You have {{attemptsRemaining}} contact attempts left in this
            cycle; we will follow up by {{contactChannel}} if we do not hear from you.
            """),

        new("case.insufficiency-raised", NotificationChannel.Sms,
            null,
            "OptimaFY: case {{referenceNumber}} needs more information ({{missingItems}}). Please reply before {{dueAt}}."),

        new("insufficiency.attempt-1", NotificationChannel.Email,
            "OptimaFY: missing documents for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            This is our first reminder about case {{referenceNumber}}. We still need:

            {{missingItems}}

            Please reply before {{dueAt}} so we can continue the checks.
            """),

        new("insufficiency.attempt-2", NotificationChannel.Email,
            "OptimaFY: second reminder for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            We still have not received the missing information for case {{referenceNumber}}:

            {{missingItems}}

            If we do not hear from you before {{dueAt}} we will try to reach you by telephone.
            """),

        new("insufficiency.attempt-6", NotificationChannel.Sms,
            null,
            "OptimaFY: final reminder for case {{referenceNumber}}. Missing: {{missingItems}}. Reply before {{dueAt}}."),

        new("insufficiency.attempt-7", NotificationChannel.Sms,
            null,
            "OptimaFY: last reminder for case {{referenceNumber}}. Without the missing documents by {{dueAt}} the case will be closed."),

        // WhatsApp: the same seven attempts can be delivered over WhatsApp instead of SMS (per customer mix)
        new("insufficiency.attempt-1", NotificationChannel.WhatsApp,
            null,
            "OptimaFY: this is a reminder about case {{referenceNumber}}. We still need: {{missingItems}}. " +
            "Please send them here or upload them in the portal before {{dueAt}}."),

        new("insufficiency.attempt-2", NotificationChannel.WhatsApp,
            null,
            "OptimaFY: second reminder for case {{referenceNumber}}. Missing: {{missingItems}}. " +
            "Please reply before {{dueAt}} or we will try to reach you by telephone."),

        new("insufficiency.attempt-6", NotificationChannel.WhatsApp,
            null,
            "OptimaFY: final reminder for case {{referenceNumber}}. Missing: {{missingItems}}. Reply before {{dueAt}}."),

        new("insufficiency.attempt-7", NotificationChannel.WhatsApp,
            null,
            "OptimaFY: last reminder for case {{referenceNumber}}. Without the missing documents by {{dueAt}} the case will be closed."),

        // the end of the response window: IMS tells the team leader (BRD §8 / §6.5)
        new("insuff.window-expired", NotificationChannel.Email,
            "OptimaFY: response window expired for case {{referenceNumber}}",
            """
            Hello {{agentName}},

            The {{windowDays}} working day response window for case {{referenceNumber}} expired on {{dueAt}}
            with {{attemptsDone}} contact attempts made and no corrections received.

            The case has left the IMT queue and is now on the QA desk (BRD §6.5).

            Missing items: {{missingItems}}
            """),

        // corrections and decisions
        new("case.corrections-accepted", NotificationChannel.Email,
            "OptimaFY: corrections received for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            We have received the corrections for case {{referenceNumber}} and the validation team will
            review them shortly. We will contact you if anything else is required.
            """),

        new("case.corrections-rejected", NotificationChannel.Sms,
            null,
            "OptimaFY: corrections for case {{referenceNumber}} were rejected ({{reason}}). Please resubmit before {{dueAt}}."),

        new("case.corrections-rejected", NotificationChannel.Email,
            "OptimaFY: corrections rejected for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            The corrections submitted for case {{referenceNumber}} could not be accepted.

            Reason: {{reason}}

            Please resubmit before {{dueAt}} or contact us if you believe this is a mistake.
            """),

        new("case.marked-sufficient", NotificationChannel.Email,
            "OptimaFY: case {{referenceNumber}} is now sufficient",
            """
            Dear {{applicantName}},

            All checks for case {{referenceNumber}} are complete and your evidence has been marked
            sufficient. No further action is required from you at this stage.
            """),

        new("case.finalised", NotificationChannel.Email,
            "OptimaFY: case {{referenceNumber}} finalised",
            """
            Dear {{applicantName}},

            Case {{referenceNumber}} was finalised on {{sentAt}} and your application file is now closed.

            You do not need to take any further action.
            """),

        new("case.finalised", NotificationChannel.Sms,
            null,
            "OptimaFY: case {{referenceNumber}} has been finalised on {{sentAt}}."),

        // internal desks
        new("case.handed-to-qa", NotificationChannel.Email,
            "OptimaFY: case {{referenceNumber}} handed to QA",
            """
            Hello {{agentName}},

            Case {{referenceNumber}} has completed validation and is now on the QA desk.

            Please review the evidence pack and release the case.
            """),

        new("sla.breach", NotificationChannel.Email,
            "OptimaFY: SLA breached on case {{referenceNumber}}",
            """
            Hello {{agentName}},

            Case {{referenceNumber}} has breached its SLA band ({{band}}); the deadline was {{dueAt}}.

            Please prioritise this case and record the reason for the delay.
            """),

        new("spoke.mlr-gap", NotificationChannel.Email,
            "OptimaFY: MLR gap on case {{referenceNumber}}",
            """
            Hello {{agentName}},

            The {{spoke}} spoke reported missing minimum learning requirements for case {{referenceNumber}}:

            {{gaps}}

            Review the gap and raise an insufficiency if the applicant must supply more evidence.
            """),

        // applicant self-service: sign-up, the one-time code, a temporary password and a password change
        new("auth.applicant-welcome", NotificationChannel.Email,
            "OptimaFY: welcome to your applicant account",
            """
            Dear {{applicantName}},

            Your applicant account for {{customerName}} has been created.

            Sign in with your email address and the password you chose. We will email you a one-time code
            each time you sign in.

            You can follow the progress of your cases from your applicant dashboard.
            """),

        new("auth.otp", NotificationChannel.Email,
            "OptimaFY: your one-time code",
            """
            Dear {{applicantName}},

            Your OptimaFY one-time code for {{purpose}} is {{otpCode}}.

            It expires in {{expiresInMinutes}} minute(s). If you did not ask for this code, do not share it
            and sign in to review your account.
            """),

        new("auth.temporary-password", NotificationChannel.Email,
            "OptimaFY: your temporary password",
            """
            Dear {{applicantName}},

            Your applicant account has a temporary password: {{temporaryPassword}}

            Sign in with {{email}} and this password. You will be asked to choose a new password before you
            can continue.
            """),

        new("auth.password-changed", NotificationChannel.Email,
            "OptimaFY: your password was changed",
            """
            Dear {{applicantName}},

            Your applicant account password was changed on {{changedAt}} and every signed-in session was
            signed out.

            If this was not you, reset your password immediately and contact your client administrator.
            """),

        // corporate portal (roadmap item 19, slice 9): the same two emails worded for a business-partner
        // account, so a corporate user is never addressed as an applicant
        new("corporate.auth.otp", NotificationChannel.Email,
            "OptimaFY: your corporate portal one-time code",
            """
            Dear {{applicantName}},

            Your OptimaFY corporate portal one-time code for {{purpose}} is {{otpCode}}.

            It expires in {{expiresInMinutes}} minute(s). If you did not ask for this code, do not share it
            and sign in to your corporate portal to review your account.
            """),

        new("corporate.auth.password-changed", NotificationChannel.Email,
            "OptimaFY: your corporate portal password was changed",
            """
            Dear {{applicantName}},

            Your corporate portal password was changed on {{changedAt}} and every signed-in session was
            signed out.

            If this was not you, reset your password immediately and contact your OptimaFY account manager.
            """),

        // corporate portal (roadmap item 19, slice 10): a PRO attached a document to an open insufficiency on
        // the applicant's behalf - worded for the uploader, not for the applicant
        new("corporate.case.insufficiency-document-uploaded", NotificationChannel.Email,
            "OptimaFY: document received for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            We have received the document you uploaded on the applicant's behalf for case {{referenceNumber}}
            (check {{checkCode}}).

            Our validation team will review it and contact the applicant if anything else is needed.
            """),

        // applicant portal: a draft was left untouched and the applicant has not finished it yet
        new("case.draft-reminder", NotificationChannel.Email,
            "OptimaFY: finish your application {{draftNumber}}",
            """
            Dear {{applicantName}},

            Your application {{draftNumber}} for package {{packageCode}} is still waiting to be finished.

            Pick up where you left off: {{resumeUrl}}

            If you no longer need this application, you can ignore this message.
            """),

        // applicant portal: an applicant attached a document to an open insufficiency
        new("case.insufficiency-document-uploaded", NotificationChannel.Email,
            "OptimaFY: document received for case {{referenceNumber}}",
            """
            Dear {{applicantName}},

            We have received the document you uploaded for case {{referenceNumber}} (check {{checkCode}}).
            Our validation team will review it and contact you if anything else is needed.
            """),

        new("case.insufficiency-document-uploaded", NotificationChannel.Sms,
            null,
            "OptimaFY: document received for case {{referenceNumber}} ({{checkCode}})."),
    ];

    /// <summary>
    /// Inserts any default that is missing; rows that already exist (including operator edits) are left
    /// untouched. Returns how many templates were created.
    /// </summary>
    public static async Task<int> SeedDefaultsAsync(
        NotificationDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var existing = await db.Templates
            .AsNoTracking()
            .Select(template => new { template.Key, template.Channel, template.Locale })
            .ToArrayAsync(cancellationToken);

        var known = existing
            .Select(item => $"{item.Key}|{(byte)item.Channel}|{item.Locale}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;

        foreach (var definition in Defaults)
        {
            if (!known.Add($"{definition.Key}|{(byte)definition.Channel}|{definition.Locale}"))
            {
                continue;
            }

            db.Templates.Add(NotificationTemplate.Create(
                definition.Key,
                definition.Channel,
                definition.Subject,
                definition.Body,
                now,
                definition.Locale));

            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return added;
    }

    /// <summary>Every token the shipped templates use; the docs and the smoke script quote this list.</summary>
    public static IReadOnlyList<string> TokensUsed() =>
        Defaults
            .SelectMany(definition => NotificationTemplateRenderer.TokensIn(definition.Subject)
                .Concat(NotificationTemplateRenderer.TokensIn(definition.Body)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
