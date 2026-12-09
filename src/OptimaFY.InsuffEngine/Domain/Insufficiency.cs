using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;

namespace OptimaFY.InsuffEngine.Domain;

/// <summary>
/// One of the seven contact attempts — and one line of the follow-up log (BRD §6.4): attempt number,
/// channel, when it happened, who performed it, the outcome, the free-text notes and the evidence that
/// was asked for and kept. An automated attempt (email, SMS, WhatsApp) is filled in by the engine from
/// the notification outcome; a telephone attempt is filled in by the IMT agent through the API.
/// </summary>
public sealed class InsufficiencyAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid InsufficiencyId { get; set; }

    public int AttemptNumber { get; set; }

    public AttemptChannel Channel { get; set; }

    public AttemptStatus Status { get; set; } = AttemptStatus.Scheduled;

    public AttemptOutcome? Outcome { get; set; }

    public DateTimeOffset? ScheduledFor { get; set; }

    public DateTimeOffset? PerformedAt { get; set; }

    public string? PerformedBy { get; set; }

    public string? Notes { get; set; }

    /// <summary>Email address, phone number or WhatsApp number the attempt used.</summary>
    public string? Recipient { get; set; }

    /// <summary>NotificationEngine message id; the correlation key of an automated attempt.</summary>
    public Guid? NotificationId { get; set; }

    /// <summary>Notification type the message was rendered from (e.g. <c>insufficiency.attempt-2</c>).</summary>
    public string? TemplateKey { get; set; }

    public string? ProviderMessageId { get; set; }

    /// <summary>True once a message went out asking the applicant to send the missing evidence.</summary>
    public bool EvidenceRequested { get; set; }

    // --- Telephone details (BRD §6.4: the call is recorded, never back-dated) -----------------

    public string? CalledNumber { get; set; }

    public int? CallDurationSeconds { get; set; }

    /// <summary>Evidence kept against this follow-up (images, PDFs).</summary>
    public List<FollowUpEvidence> Evidence { get; set; } = [];

    public bool IsPerformed => Status == AttemptStatus.Performed;
}

/// <summary>
/// One file kept as proof of a follow-up: the screenshot of a WhatsApp/SMS thread, the scanned form or
/// the photo the applicant sent back. The bytes live on disk (<c>Insufficiency:EvidencePath</c>); the row
/// keeps the metadata the API and the audit trail need.
/// </summary>
public sealed class FollowUpEvidence
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AttemptId { get; set; }

    public Guid InsufficiencyId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    /// <summary>Path relative to the configured evidence root; never an absolute path.</summary>
    public string StoragePath { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public string UploadedBy { get; set; } = string.Empty;

    public DateTimeOffset UploadedAt { get; set; }

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Where the follow-ups go. BRD §9.3: communications are issued in Arabic for applicants whose
/// nationality is an Arab country and in English for everyone else, so the locale travels with the contact.
/// </summary>
public sealed record FollowUpContact(string? Email, string? Phone, string? Locale = null, string? Name = null)
{
    public static readonly FollowUpContact None = new(null, null);

    public string? For(AttemptChannel channel) => channel switch
    {
        AttemptChannel.Email => Email,
        _ => Phone,
    };
}


/// <summary>
/// What the clock looks like at a given instant. Remaining time is always derived, never stored, so
/// two readers asking at the same moment always see the same number.
/// </summary>
public sealed record InsufficiencyClock(
    SlaClockState State,
    SlaBand Band,
    double ElapsedWorkingDays,
    double RemainingWorkingDays,
    double RemainingWorkingHours,
    double RemainingWorkingMinutes,
    double PercentUsed,
    DateTimeOffset StartedAt,
    DateTimeOffset WindowEndsAt,
    bool Expired,
    DateTimeOffset? PausedAt,
    DateTimeOffset? ClosedAt,
    int? NextAttemptNumber,
    DateTimeOffset? NextAttemptDueAt,
    int AttemptsRemaining,
    AttemptChannel? NextAttemptChannel = null,
    IReadOnlyList<AttemptChannel>? FollowUpPlan = null,
    int EvidenceCount = 0);

/// <summary>Result of a sweep evaluation: the snapshot plus the transitions it produced.</summary>
public sealed record InsufficiencyClockEvaluation(
    InsufficiencyClock Clock,
    SlaBand PreviousBand,
    bool BandChanged,
    bool Expired,
    SlaClockState State);

/// <summary>
/// The insufficiency aggregate: eight statuses, seven scheduled attempts, a per-customer response
/// window and a clock that runs on working time only. Working-time arithmetic is delegated to
/// <see cref="IWorkingDayCalendar"/>; pause/resume accounting to <see cref="WorkingTimeClock"/>.
/// </summary>
public sealed class Insufficiency
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; private set; }

    public string ReferenceNumber { get; private set; } = string.Empty;

    /// <summary>Normalized customer key; empty means the house default agreement applies.</summary>
    public string? CustomerId { get; private set; }

    public InsufficiencyType Type { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    /// <summary>Where the emails go (BRD §8: applicant-facing communication).</summary>
    public string? ApplicantEmail { get; private set; }

    public string? ApplicantName { get; private set; }

    /// <summary>Where the SMS, WhatsApp and telephone follow-ups go (E.164 where possible).</summary>
    public string? ApplicantPhone { get; private set; }

    /// <summary>Preferred language of the communication (BRD §9.3); empty means the engine default.</summary>
    public string? Locale { get; private set; }

    // --- Who is working the gap (the worklist filters on these) ------------------------------

    /// <summary>The IMT agent who owns the gap; seeded from the case owner when the case raises it.</summary>
    public string? AssignedTo { get; private set; }

    public DateTimeOffset? AssignedAt { get; private set; }

    public string? AssignedBy { get; private set; }

    /// <summary>Operator marker; never changes the lifecycle status.</summary>
    public InsufficiencyMark Mark { get; private set; } = InsufficiencyMark.None;

    public DateTimeOffset? MarkedAt { get; private set; }

    public string? MarkedBy { get; private set; }

    public string? MarkNote { get; private set; }

    /// <summary>
    /// The channel mix of the seven attempts, snapshotted with the service level so a contract change never
    /// rewrites a plan that is already running (e.g. "email,email,call,call,call,sms,whatsapp").
    /// </summary>
    public string FollowUpChannelPlan { get; private set; } = InsufficiencyPlan.DefaultChannelPlan;

    public InsufficiencyStatusId Status { get; private set; }

    public DateTimeOffset RaisedAt { get; private set; }

    public DateTimeOffset WindowStartedAt { get; private set; }

    /// <summary>The deadline printed on the clock: window start + the customer's working days.</summary>
    public DateTimeOffset WindowEndsAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset? NextAttemptDueAt { get; private set; }

    /// <summary>Last attempt number a "due" reminder was published for; keeps the sweep idempotent.</summary>
    public int LastNotifiedAttemptNumber { get; private set; }

    // --- The service level snapshotted when the insufficiency was raised ---------------------
    // A later edit to the customer's profile must never rewrite the deadline of a case in flight.

    public string SlaProfileName { get; private set; } = InsufficiencySlaPolicy.DefaultName;

    public int ResponseWindowWorkingDays { get; private set; } = InsufficiencyPlan.ResponseWindowWorkingDays;

    public double GreenMaxDays { get; private set; } = SlaThresholds.Insufficiency.GreenMax;

    public double AmberMaxDays { get; private set; } = SlaThresholds.Insufficiency.AmberMax;

    public double RedMaxDays { get; private set; } = SlaThresholds.Insufficiency.RedMax;

    public double PurpleMaxDays { get; private set; } = SlaThresholds.Insufficiency.PurpleMax;

    public bool PauseWindowWhileReviewing { get; private set; } = true;

    /// <summary>Dimension and calendar the window is measured in (snapshotted with the window itself).</summary>
    public TatUnit Unit { get; private set; } = TatUnit.WorkingDays;

    /// <summary>The working week the window is measured on, as CSV.</summary>
    public string WeekCsv { get; private set; } = string.Empty;

    /// <summary>How many follow-up attempts this insufficiency makes (the plan length, snapshotted).</summary>
    public int AttemptLimit { get; private set; } = InsufficiencyPlan.MaxAttempts;

    /// <summary>The offsets between attempts, relative to the previous one, as CSV.</summary>
    public string AttemptDelaysCsv { get; private set; } = string.Empty;

    // --- The clock ---------------------------------------------------------------------------

    public SlaBand Band { get; private set; } = SlaBand.Green;

    public SlaClockState ClockState { get; private set; } = SlaClockState.Running;

    /// <summary>Working minutes accumulated before the current running segment (pause/resume).</summary>
    public double ConsumedMinutes { get; private set; }

    public DateTimeOffset? RunningSince { get; private set; }

    public DateTimeOffset? PausedAt { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public DateTimeOffset LastEvaluatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public List<InsufficiencyAttempt> Attempts { get; private set; } = [];

    /// <summary>Append-only trail; see <see cref="InsufficiencyAuditEntry"/>.</summary>
    public List<InsufficiencyAuditEntry> AuditEntries { get; private set; } = [];

    public SlaThresholds Thresholds => new(GreenMaxDays, AmberMaxDays, RedMaxDays, PurpleMaxDays);

    public bool IsOpen => !InsufficiencyPlan.IsTerminal(Status);

    public bool IsDefaultProfile => SlaProfileName == InsufficiencySlaPolicy.DefaultName;

    public int? NextAttemptNumber => AttemptCount >= AttemptLimit ? null : AttemptCount + 1;

    public int AttemptsRemaining => Math.Max(0, AttemptLimit - AttemptCount);

    /// <summary>The plan this insufficiency runs on (its own snapshot, never the current profile).</summary>
    public IReadOnlyList<AttemptChannel> FollowUpChannels => InsufficiencyPlan.Parse(FollowUpChannelPlan, AttemptLimit);

    /// <summary>The offsets this insufficiency runs on (its own snapshot).</summary>
    public IReadOnlyList<int> AttemptDelays => InsufficiencyPlan.ParseDelays(AttemptDelaysCsv, AttemptLimit);

    public AttemptPlan? NextAttemptPlan =>
        NextAttemptNumber is { } number
            ? InsufficiencyPlan.For(number, FollowUpChannels, AttemptDelays)
            : null;

    /// <summary>
    /// The calendar this clock walks: the customer's own working week for a working-time unit, 24/7 for a
    /// calendar unit. Everything that reads or moves the window goes through it, so "three calendar days" and
    /// "three working days" are one code path with two calendars.
    /// </summary>
    public IWorkingDayCalendar EffectiveCalendar(IWorkingDayCalendar calendar) =>
        Unit.UsesWorkingCalendar()
            ? (string.IsNullOrWhiteSpace(WeekCsv) ? calendar : calendar.WithWeek(WorkingWeek.Parse(WeekCsv)))
            : CalendarDayCalendar.InZoneOf(calendar);

    /// <summary>The minutes one unit of this clock represents on <paramref name="effective"/>.</summary>
    public static double MinutesPerUnit(TatUnit unit, IWorkingDayCalendar effective) =>
        unit.IsHours() ? 60d : effective.WorkingMinutesPerDay;

    public int EvidenceCount => Attempts.Sum(attempt => attempt.Evidence.Count);

    public FollowUpContact Contact => new(ApplicantEmail, ApplicantPhone, Locale);

    public InsufficiencyAttempt? AttemptFor(int attemptNumber) =>
        Attempts.FirstOrDefault(attempt => attempt.AttemptNumber == attemptNumber);

    public static Insufficiency Raise(
        Guid caseId,
        string referenceNumber,
        InsufficiencyType type,
        string reason,
        string? customerId,
        InsufficiencySlaPolicy policy,
        DateTimeOffset now,
        IWorkingDayCalendar calendar,
        FollowUpContact? contact = null,
        string? ownerAgentId = null,
        string? actor = null)
    {
        var normalized = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);

        var insufficiency = new Insufficiency
        {
            CaseId = caseId,
            ReferenceNumber = referenceNumber,
            CustomerId = normalized.Length == 0 ? null : normalized,
            Type = type,
            Reason = reason,
            ApplicantEmail = Trimmed(contact?.Email),
            ApplicantName = Trimmed(contact?.Name),
            ApplicantPhone = Trimmed(contact?.Phone),
            Locale = Trimmed(contact?.Locale),
            // The plan is frozen here, next to the window: a later profile edit must not reshuffle
            // the contacts of a case the applicant is already being chased about.
            FollowUpChannelPlan = InsufficiencyPlan.Format(policy.ResolvedFollowUpChannels),
            Status = InsufficiencyStatusId.Identified,
            RaisedAt = now,
            // The window opens at the first working moment: raising a gap on a weekend does not burn
            // the applicant's response time.
            WindowStartedAt = calendar.NextWorkingMoment(now),
            SlaProfileName = policy.Name,
            ResponseWindowWorkingDays = policy.ResponseWindowWorkingDays,
            GreenMaxDays = policy.Thresholds.GreenMax,
            AmberMaxDays = policy.Thresholds.AmberMax,
            RedMaxDays = policy.Thresholds.RedMax,
            PurpleMaxDays = policy.Thresholds.PurpleMax,
            PauseWindowWhileReviewing = policy.PauseWindowWhileReviewing,
            Unit = policy.Unit,
            WeekCsv = policy.WorkingWeek.Trim(),
            AttemptLimit = policy.AttemptCount,
            AttemptDelaysCsv = TatAgreement.FormatDelays(policy.ResolvedAttemptDelays),
            Band = SlaBand.Green,
            ClockState = SlaClockState.Running,
            ConsumedMinutes = 0,
            LastEvaluatedAt = now,
        };

        // The window opens at the first working moment and closes after the promised number of units, both
        // measured on the customer's own calendar: raising a gap on a weekend does not burn the applicant's
        // response time, and a "three calendar days" contract is not stretched by a working week.
        var effective = insufficiency.EffectiveCalendar(calendar);

        insufficiency.WindowStartedAt = effective.NextWorkingMoment(now);
        insufficiency.WindowEndsAt = policy.Unit.IsHours()
            ? effective.AddWorkingHours(insufficiency.WindowStartedAt, policy.ResponseWindowWorkingDays)
            : effective.AddWorkingDays(insufficiency.WindowStartedAt, policy.ResponseWindowWorkingDays);

        insufficiency.RunningSince = insufficiency.WindowStartedAt;

        insufficiency.ScheduleNextAttempt(calendar, now);

        insufficiency.Audit(
            InsufficiencyAuditActions.Raised, now, actor, to: InsufficiencyStatusId.Identified, note: reason);

        if (!string.IsNullOrWhiteSpace(ownerAgentId))
        {
            // The case owner is the person already chasing this file, so the gap starts in their queue.
            insufficiency.AssignedTo = ownerAgentId!.Trim();
            insufficiency.AssignedAt = now;
            insufficiency.AssignedBy = Trimmed(actor) ?? "case-engine";

            insufficiency.Audit(
                InsufficiencyAuditActions.Assigned, now, insufficiency.AssignedBy, note: "case owner at raise");
        }

        return insufficiency;
    }

    /// <summary>Assigns (or re-assigns) the IMT agent who works the gap. Any open or closed item may move.</summary>
    public Result Assign(string agentId, string assignedBy, DateTimeOffset now, string? note = null)
    {
        if (string.IsNullOrWhiteSpace(agentId))
        {
            return Result.Fail(ErrorCodes.ValidationFailed, "An agent id is required.");
        }

        var trimmed = agentId.Trim();

        if (trimmed.Length > MaxActorLength)
        {
            return Result.Fail(ErrorCodes.ValidationFailed,
                $"An agent id cannot be longer than {MaxActorLength} characters.");
        }

        if (string.Equals(AssignedTo, trimmed, StringComparison.Ordinal))
        {
            return Result.Fail(ErrorCodes.OwnerUnchanged, $"The insufficiency is already assigned to '{trimmed}'.");
        }

        var previous = AssignedTo;

        AssignedTo = trimmed;
        AssignedAt = now;
        AssignedBy = Trimmed(assignedBy) ?? "system";

        Audit(InsufficiencyAuditActions.Assigned, now, AssignedBy,
            note: BuildNote(note, previous is null ? "assigned" : $"reassigned from {previous}"));

        return Result.Ok();
    }

    /// <summary>Puts the item back in the shared queue.</summary>
    public Result ClearAssignment(string clearedBy, DateTimeOffset now, string? note = null)
    {
        if (AssignedTo is null)
        {
            return Result.Fail(ErrorCodes.Conflict, "The insufficiency is not assigned to anyone.");
        }

        var previous = AssignedTo;

        AssignedTo = null;
        AssignedAt = null;
        AssignedBy = null;

        Audit(InsufficiencyAuditActions.AssignmentCleared, now, clearedBy,
            note: BuildNote(note, $"previous: {previous}"));

        return Result.Ok();
    }

    /// <summary>Sets the operator marker (Acknowledged / UnderReview / Flagged). Allowed on closed items too.</summary>
    public Result SetMark(InsufficiencyMark mark, string markedBy, DateTimeOffset now, string? note = null)
    {
        if (!Enum.IsDefined(mark))
        {
            return Result.Fail(ErrorCodes.ValidationFailed,
                $"'{(int)mark}' is not a known insufficiency mark.");
        }

        if (mark == InsufficiencyMark.None)
        {
            return Result.Fail(ErrorCodes.ValidationFailed,
                "Use the clear operation to remove a mark; a mark must be Acknowledged, UnderReview or Flagged.");
        }

        if (Mark == mark && string.Equals(MarkNote, Trimmed(note), StringComparison.Ordinal))
        {
            return Result.Fail(ErrorCodes.OwnerUnchanged, $"The insufficiency is already marked '{mark}'.");
        }

        Mark = mark;
        MarkedAt = now;
        MarkedBy = Trimmed(markedBy) ?? "system";
        MarkNote = Trimmed(note) is { Length: > 0 } text ? text[..Math.Min(text.Length, MaxNoteLength)] : null;

        Audit(InsufficiencyAuditActions.Marked, now, MarkedBy, note: BuildNote(MarkNote, mark.ToString()));

        return Result.Ok();
    }

    /// <summary>Removes the operator marker.</summary>
    public Result ClearMark(string clearedBy, DateTimeOffset now)
    {
        if (Mark == InsufficiencyMark.None)
        {
            return Result.Fail(ErrorCodes.Conflict, "The insufficiency carries no mark.");
        }

        var previous = Mark;

        Mark = InsufficiencyMark.None;
        MarkedAt = null;
        MarkedBy = null;
        MarkNote = null;

        Audit(InsufficiencyAuditActions.MarkCleared, now, clearedBy, note: previous.ToString());

        return Result.Ok();
    }

    public Result RaiseToApplicant(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null) =>
        Transition(InsufficiencyStatusId.RaisedToApplicant, now, calendar, actor);

    public Result RecordResponse(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null) =>
        Transition(InsufficiencyStatusId.ResponseReceived, now, calendar, actor);

    public Result Resolve(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null)
    {
        var result = Transition(InsufficiencyStatusId.Resolved, now, calendar, actor);

        if (result.IsSuccess)
        {
            ResolvedAt = now;
        }

        return result;
    }

    public Result Return(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null) =>
        Transition(InsufficiencyStatusId.Returned, now, calendar, actor);

    public Result MarkFulfilmentUnsuccessful(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null) =>
        Transition(InsufficiencyStatusId.FulfilmentUnsuccessful, now, calendar, actor);

    /// <summary>Issues the next follow-up in the plan (Follow Up 1 / Follow Up 2).</summary>
    public Result IssueFollowUp(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null)
    {
        var next = Status switch
        {
            InsufficiencyStatusId.RaisedToApplicant => InsufficiencyStatusId.FollowUp1Issued,
            InsufficiencyStatusId.FollowUp1Issued => InsufficiencyStatusId.FollowUp2Issued,
            _ => (InsufficiencyStatusId?)null,
        };

        return next is null
            ? Result.Fail(ErrorCodes.StatusNotAllowed,
                $"A follow-up cannot be issued while the insufficiency is '{Status}'.")
            : Transition(next.Value, now, calendar, actor);
    }
    /// <summary>
    /// Records an attempt by hand (an IMT agent logging a bounce, or a call made outside the API).
    /// Attempts are performed in plan order and the outcome must fit the planned channel.
    /// </summary>
    public Result<InsufficiencyAttempt> RecordAttempt(
        int attemptNumber,
        AttemptOutcome outcome,
        string performedBy,
        string? notes,
        DateTimeOffset now,
        IWorkingDayCalendar calendar)
    {
        var (attempt, plan, error) = Prepare(attemptNumber);

        if (error is not null)
        {
            return Result<InsufficiencyAttempt>.Fail(error);
        }

        var mismatch = ValidateOutcome(plan!, outcome);

        if (mismatch is not null)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.ValidationFailed, mismatch);
        }

        if (!Attempts.Contains(attempt!))
        {
            Attempts.Add(attempt!);
        }

        Complete(attempt!, outcome, performedBy, now, calendar);

        attempt!.Notes = notes;

        Audit(InsufficiencyAuditActions.AttemptRecorded, now, performedBy,
            attemptNumber: attemptNumber, note: BuildNote(notes, plan!.Channel.ToString()));

        return Result<InsufficiencyAttempt>.Ok(attempt);
    }

    /// <summary>
    /// Records a telephone follow-up (BRD §6.4): outcome, who called, which number, how long the call
    /// lasted and the notes. The timestamp is the server's — an attempt can never be back-dated.
    /// </summary>
    public Result<InsufficiencyAttempt> RecordCall(
        int attemptNumber,
        AttemptOutcome outcome,
        string performedBy,
        string? calledNumber,
        int? durationSeconds,
        string? notes,
        DateTimeOffset now,
        IWorkingDayCalendar calendar)
    {
        var (attempt, plan, error) = Prepare(attemptNumber);

        if (error is not null)
        {
            return Result<InsufficiencyAttempt>.Fail(error);
        }

        if (plan!.Channel != AttemptChannel.Call)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.ValidationFailed,
                $"Attempt {attemptNumber} is a {plan.Channel} attempt; call details belong to a call attempt.");
        }

        if (string.IsNullOrWhiteSpace(calledNumber))
        {
            return Result<InsufficiencyAttempt>.Fail(
                ErrorCodes.ValidationFailed, "The number that was called is required.");
        }

        if (durationSeconds is < 0)
        {
            return Result<InsufficiencyAttempt>.Fail(
                ErrorCodes.ValidationFailed, "The call duration cannot be negative.");
        }

        var mismatch = ValidateOutcome(plan, outcome);

        if (mismatch is not null)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.ValidationFailed, mismatch);
        }

        if (!Attempts.Contains(attempt!))
        {
            Attempts.Add(attempt!);
        }

        Complete(attempt!, outcome, performedBy, now, calendar);

        attempt!.CalledNumber = calledNumber.Trim();
        attempt.CallDurationSeconds = durationSeconds;
        attempt.Recipient ??= calledNumber.Trim();
        attempt.Notes = notes;

        Audit(InsufficiencyAuditActions.AttemptRecorded, now, performedBy,
            attemptNumber: attemptNumber,
            note: BuildNote(notes, $"call {outcome} · {attempt.CalledNumber} · {durationSeconds ?? 0}s"));

        return Result<InsufficiencyAttempt>.Ok(attempt);
    }

    /// <summary>
    /// Notes that a message was handed to the NotificationEngine: the recipient, the template and the fact
    /// that evidence was requested. The attempt stays scheduled until the provider outcome arrives, so the
    /// log never claims a delivery that has not happened.
    /// </summary>
    public bool MarkNotified(int attemptNumber, string? recipient, string templateKey, DateTimeOffset now)
    {
        var attempt = AttemptFor(attemptNumber);

        if (attempt is null || attempt.IsPerformed)
        {
            return false;
        }

        attempt.Recipient = recipient ?? attempt.Recipient;
        attempt.TemplateKey = templateKey;
        attempt.EvidenceRequested = true;
        attempt.ScheduledFor ??= now;

        Audit(InsufficiencyAuditActions.NotificationDispatched, now, "system", attemptNumber: attemptNumber,
            note: $"{templateKey} → {attempt.Recipient ?? "no recipient"}");

        return true;
    }

    /// <summary>
    /// Writes a notification outcome onto the follow-up log. A delivered message makes the attempt
    /// "performed — sent"; an abandoned one is logged as a delivery failure so the plan keeps moving
    /// instead of stalling on a message that will never arrive.
    /// </summary>
    public Result<InsufficiencyAttempt> RecordNotificationOutcome(
        int attemptNumber,
        Guid notificationId,
        bool delivered,
        string? providerMessageId,
        string? error,
        DateTimeOffset now,
        IWorkingDayCalendar calendar)
    {
        var attempt = AttemptFor(attemptNumber);

        if (attempt is null || attempt.IsPerformed)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.AttemptAlreadyPerformed,
                $"Attempt {attemptNumber} is not waiting for a notification outcome.");
        }

        attempt.NotificationId = notificationId;
        attempt.ProviderMessageId = providerMessageId;

        if (!Attempts.Contains(attempt))
        {
            Attempts.Add(attempt);
        }

        Complete(
            attempt,
            delivered ? AttemptOutcome.Sent : AttemptOutcome.DeliveryFailed,
            "notification-engine",
            now,
            calendar);

        attempt.Notes = error;

        Audit(InsufficiencyAuditActions.NotificationOutcome, now, "notification-engine",
            attemptNumber: attemptNumber,
            note: BuildNote(error, delivered ? $"delivered {providerMessageId}" : "delivery failed"));

        return Result<InsufficiencyAttempt>.Ok(attempt);
    }

    /// <summary>Keeps one file against the attempt; the caller has already stored the bytes.</summary>
    public Result<FollowUpEvidence> AttachEvidence(
        int attemptNumber,
        FollowUpEvidence evidence,
        string uploadedBy,
        DateTimeOffset now,
        int maxFilesPerAttempt)
    {
        var attempt = AttemptFor(attemptNumber);

        if (attempt is null)
        {
            return Result<FollowUpEvidence>.Fail(ErrorCodes.NotFound,
                $"Attempt {attemptNumber} is not part of this follow-up plan.");
        }

        if (attempt.Evidence.Count >= maxFilesPerAttempt)
        {
            return Result<FollowUpEvidence>.Fail(ErrorCodes.DocumentLimitExceeded,
                $"Attempt {attemptNumber} already holds {maxFilesPerAttempt} pieces of evidence.");
        }

        evidence.AttemptId = attempt.Id;
        evidence.InsufficiencyId = Id;
        evidence.UploadedBy = uploadedBy;
        evidence.UploadedAt = now;

        attempt.Evidence.Add(evidence);
        attempt.EvidenceRequested = true;

        Audit(InsufficiencyAuditActions.EvidenceAttached, now, uploadedBy,
            attemptNumber: attemptNumber, evidenceId: evidence.Id, note: evidence.FileName);

        return Result<FollowUpEvidence>.Ok(evidence);
    }

    /// <summary>
    /// BRD §6.4: when corrections arrive the remaining attempts are suspended, not deleted. They resume
    /// only if the case returns to Pending.
    /// </summary>
    public void SuspendRemainingAttempts()
    {
        foreach (var attempt in Attempts.Where(item => item.Status == AttemptStatus.Scheduled))
        {
            attempt.Status = AttemptStatus.Suspended;
        }

        NextAttemptDueAt = null;
    }

    /// <summary>Re-arms the suspended attempts; the next one is due from the last performed contact.</summary>
    public void ResumeSuspendedAttempts(IWorkingDayCalendar calendar, DateTimeOffset now)
    {
        foreach (var attempt in Attempts.Where(item => item.Status == AttemptStatus.Suspended))
        {
            attempt.Status = AttemptStatus.Scheduled;
        }

        ScheduleNextAttempt(calendar, now);
    }

    /// <summary>BRD §6.5: the window elapsed without a response, so the case leaves the IMT queue.</summary>
    public Result HandOverToQa(DateTimeOffset now, IWorkingDayCalendar calendar, string? actor = null) =>
        Transition(InsufficiencyStatusId.HandedToQa, now, calendar, actor);

    /// <summary>Shared guard rails for the manual recording paths.</summary>
    private (InsufficiencyAttempt? Attempt, AttemptPlan? Plan, AppError? Error) Prepare(int attemptNumber)
    {
        if (!IsOpen)
        {
            return (null, null,
                AppError.Create(ErrorCodes.InsufficiencyClosed, "A closed insufficiency cannot receive attempts."));
        }

        var expected = AttemptCount + 1;

        if (attemptNumber != expected)
        {
            return (null, null, AppError.Create(ErrorCodes.AttemptOutOfSequence,
                $"Attempt {expected} is the next one in the plan, not {attemptNumber}."));
        }

        var plan = InsufficiencyPlan.For(attemptNumber, FollowUpChannels);
        var attempt = AttemptFor(attemptNumber);

        if (attempt is not null && attempt.IsPerformed)
        {
            return (null, null, AppError.Create(ErrorCodes.AttemptAlreadyPerformed,
                $"Attempt {attemptNumber} has already been recorded."));
        }

        attempt ??= new InsufficiencyAttempt
        {
            InsufficiencyId = Id,
            AttemptNumber = attemptNumber,
            Channel = plan.Channel,
        };

        return (attempt, plan, null);
    }

    /// <summary>An outcome must fit the channel the plan scheduled.</summary>
    private static string? ValidateOutcome(AttemptPlan plan, AttemptOutcome outcome) => plan.Channel switch
    {
        AttemptChannel.Call when outcome is AttemptOutcome.Sent or AttemptOutcome.DeliveryFailed =>
            $"Attempt {plan.AttemptNumber} is a call; record answered, no answer, wrong number or promised to submit.",
        AttemptChannel.Call => null,
        _ when outcome is AttemptOutcome.Answered or AttemptOutcome.NoAnswer or AttemptOutcome.WrongNumber
            or AttemptOutcome.PromisedToSubmit =>
            $"Attempt {plan.AttemptNumber} is a {plan.Channel} attempt; those outcomes are only valid for calls.",
        _ => null,
    };

    private void Complete(
        InsufficiencyAttempt attempt,
        AttemptOutcome outcome,
        string performedBy,
        DateTimeOffset now,
        IWorkingDayCalendar calendar)
    {
        attempt.Status = AttemptStatus.Performed;
        attempt.Outcome = outcome;
        attempt.PerformedAt = now;
        attempt.PerformedBy = performedBy;
        attempt.ScheduledFor ??= now;

        AttemptCount = Math.Max(AttemptCount, attempt.AttemptNumber);

        // The plan is relative (BRD §6.3: "3 working days after attempt N"), so the next due date is
        // measured from this contact — a late attempt moves the rest of the plan with it.
        ScheduleNextAttempt(calendar, now);
    }

    /// <summary>Queues the next planned attempt, counting from the last performed contact.</summary>
    public void ScheduleNextAttempt(IWorkingDayCalendar calendar, DateTimeOffset now)
    {
        if (AttemptCount >= InsufficiencyPlan.MaxAttempts)
        {
            NextAttemptDueAt = null;
            return;
        }

        if (Status == InsufficiencyStatusId.ResponseReceived)
        {
            // While the corrections are reviewed the plan waits: BRD §6.4 suspends, never deletes.
            NextAttemptDueAt = null;
            return;
        }

        var nextNumber = AttemptCount + 1;

        if (nextNumber > AttemptLimit)
        {
            NextAttemptDueAt = null;

            return;
        }

        var plan = InsufficiencyPlan.For(nextNumber, FollowUpChannels, AttemptDelays);

        var effective = EffectiveCalendar(calendar);

        var anchor = Attempts
            .Where(item => item.IsPerformed && item.PerformedAt is not null)
            .OrderByDescending(item => item.AttemptNumber)
            .Select(item => item.PerformedAt)
            .FirstOrDefault() ?? WindowStartedAt;

        NextAttemptDueAt = effective.AddWorkingDays(anchor, plan.DelayWorkingDays);

        var scheduled = Attempts.FirstOrDefault(item => item.AttemptNumber == nextNumber);

        if (scheduled is not null)
        {
            scheduled.Channel = plan.Channel;
            scheduled.ScheduledFor = NextAttemptDueAt;
            scheduled.Status = AttemptStatus.Scheduled;
            return;
        }

        Attempts.Add(new InsufficiencyAttempt
        {
            InsufficiencyId = Id,
            AttemptNumber = nextNumber,
            Channel = plan.Channel,
            Status = AttemptStatus.Scheduled,
            ScheduledFor = NextAttemptDueAt,
        });
    }

    /// <summary>
    /// Claims the "attempt N is due" reminder. Returns <c>false</c> when the attempt is not due yet or
    /// a reminder was already published for it, so repeated sweeps never flood the bus.
    /// </summary>
    public bool TryClaimAttemptNotice(DateTimeOffset now)
    {
        var next = NextAttemptNumber;

        if (next is null || NextAttemptDueAt is null || now < NextAttemptDueAt)
        {
            return false;
        }

        if (LastNotifiedAttemptNumber >= next.Value)
        {
            return false;
        }

        LastNotifiedAttemptNumber = next.Value;

        return true;
    }

    public bool IsWindowExpired(DateTimeOffset now) => IsOpen && now >= WindowEndsAt;
    /// <summary>Current remaining time, band and attempt information. Never mutates the aggregate.</summary>
    public InsufficiencyClock ReadClock(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var effective = EffectiveCalendar(calendar);
        var perDay = MinutesPerUnit(Unit, effective);
        var clock = WorkingTimeClock.Restore(WindowStartedAt, ConsumedMinutes, RunningSince);
        var consumed = clock.ElapsedMinutesAt(now, effective);
        var windowMinutes = ResponseWindowWorkingDays * perDay;
        var elapsedDays = perDay <= 0 ? 0 : consumed / perDay;
        var remainingMinutes = Math.Max(0, windowMinutes - consumed);
        var expired = elapsedDays >= ResponseWindowWorkingDays || IsWindowExpired(now);

        return new InsufficiencyClock(
            ClockState,
            Thresholds.Classify(elapsedDays),
            Math.Round(elapsedDays, 4),
            Math.Round(perDay <= 0 ? 0 : remainingMinutes / perDay, 4),
            Math.Round(remainingMinutes / 60d, 2),
            Math.Round(remainingMinutes, 2),
            Math.Round(windowMinutes <= 0 ? 100 : Math.Min(100, consumed / windowMinutes * 100d), 2),
            WindowStartedAt,
            WindowEndsAt,
            expired,
            PausedAt,
            ClosedAt,
            NextAttemptNumber,
            NextAttemptDueAt,
            AttemptsRemaining,
            NextAttemptPlan?.Channel,
            FollowUpChannels,
            EvidenceCount);
    }

    /// <summary>Recomputes the band and moves the clock to <see cref="SlaClockState.Expired"/> on breach.</summary>
    public InsufficiencyClockEvaluation Evaluate(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        var previous = Band;
        var snapshot = ReadClock(now, calendar);

        Band = snapshot.Band;
        LastEvaluatedAt = now;

        if (previous != Band)
        {
            Audit(InsufficiencyAuditActions.BandChanged, now, "system", note: $"{previous} → {Band}");
        }

        if (snapshot.Expired && ClockState == SlaClockState.Running)
        {
            ClockState = SlaClockState.Expired;
            ExpiredAt = now;
        }

        return new InsufficiencyClockEvaluation(
            snapshot, previous, previous != Band, snapshot.Expired, ClockState);
    }

    public bool PauseClock(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        if (ClockState != SlaClockState.Running)
        {
            return false;
        }

        var clock = WorkingTimeClock.Restore(WindowStartedAt, ConsumedMinutes, RunningSince);
        clock.Pause(now, calendar);

        ConsumedMinutes = clock.ConsumedMinutes;
        RunningSince = null;
        ClockState = SlaClockState.Paused;
        PausedAt = now;
        LastEvaluatedAt = now;

        return true;
    }

    public bool ResumeClock(DateTimeOffset now)
    {
        if (ClockState != SlaClockState.Paused)
        {
            return false;
        }

        RunningSince = now;
        PausedAt = null;
        ClockState = SlaClockState.Running;
        LastEvaluatedAt = now;

        return true;
    }

    public bool CloseClock(DateTimeOffset now, IWorkingDayCalendar calendar)
    {
        if (ClockState == SlaClockState.Closed)
        {
            return false;
        }

        if (RunningSince is not null)
        {
            var clock = WorkingTimeClock.Restore(WindowStartedAt, ConsumedMinutes, RunningSince);
            clock.Pause(now, calendar);
            ConsumedMinutes = clock.ConsumedMinutes;
            RunningSince = null;
        }

        ClockState = SlaClockState.Closed;
        PausedAt = null;
        ClosedAt = now;
        LastEvaluatedAt = now;

        return true;
    }

    private Result Transition(
        InsufficiencyStatusId to,
        DateTimeOffset now,
        IWorkingDayCalendar calendar,
        string? actor = null)
    {
        if (!InsufficiencyPlan.CanTransition(Status, to))
        {
            return Result.Fail(ErrorCodes.StatusNotAllowed,
                $"Insufficiency cannot move from '{Status}' to '{to}'.");
        }

        var previous = Status;

        Status = to;

        if (InsufficiencyPlan.IsTerminal(to))
        {
            ResolvedAt = now;
            NextAttemptDueAt = null;
            CancelScheduledAttempts();
            CloseClock(now, calendar);
        }
        else if (to == InsufficiencyStatusId.ResponseReceived
                 && PauseWindowWhileReviewing
                 && ClockState == SlaClockState.Running)
        {
            // The applicant cannot act while the corrections are reviewed, so the window is suspended
            // and the remaining attempts wait with it (BRD §6.4: suspended, not deleted).
            PauseClock(now, calendar);
            SuspendRemainingAttempts();
        }
        else if (previous == InsufficiencyStatusId.ResponseReceived
                 && ClockState == SlaClockState.Paused)
        {
            // Corrections rejected: the clock resumes with exactly the time that was left and the plan
            // re-arms from the last contact.
            ResumeClock(now);
            ResumeSuspendedAttempts(calendar, now);
        }

        Audit(InsufficiencyAuditActions.StatusChanged, now, actor, from: previous, to: to);

        if (ClockState == SlaClockState.Paused && PausedAt == now)
        {
            Audit(InsufficiencyAuditActions.ClockPaused, now, actor, from: previous, to: to);
        }

        if (ClockState == SlaClockState.Closed && ClosedAt == now)
        {
            Audit(InsufficiencyAuditActions.ClockClosed, now, actor, from: previous, to: to);
        }

        if (previous == InsufficiencyStatusId.ResponseReceived && ClockState == SlaClockState.Running)
        {
            Audit(InsufficiencyAuditActions.ClockResumed, now, actor, from: previous, to: to);
        }

        return Result.Ok();
    }

    /// <summary>A closed insufficiency has no pending contacts left to make.</summary>
    private void CancelScheduledAttempts()
    {
        foreach (var attempt in Attempts.Where(item =>
                     item.Status is AttemptStatus.Scheduled or AttemptStatus.Suspended))
        {
            attempt.Status = AttemptStatus.Cancelled;
        }
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Longest actor/agent identifier the API and the schema accept.</summary>
    public const int MaxActorLength = 100;

    /// <summary>
    /// Appends one line to the audit trail. Callers are the aggregate's own transitions, so no code path
    /// can change state without leaving a row behind; the row is persisted with the same SaveChanges.
    /// </summary>
    private void Audit(
        string action,
        DateTimeOffset now,
        string? actor,
        InsufficiencyStatusId? from = null,
        InsufficiencyStatusId? to = null,
        int? attemptNumber = null,
        Guid? evidenceId = null,
        string? note = null) =>
        AuditEntries.Add(new InsufficiencyAuditEntry
        {
            InsufficiencyId = Id,
            CaseId = CaseId,
            Action = action,
            FromStatus = from,
            ToStatus = to,
            Actor = Trimmed(actor) is { Length: > 0 } name ? name[..Math.Min(name.Length, MaxActorLength)] : "system",
            OccurredAt = now,
            AttemptNumber = attemptNumber,
            EvidenceId = evidenceId,
            Note = Trimmed(note) is { Length: > 0 } text ? text[..Math.Min(text.Length, MaxNoteLength)] : null,
        });

    /// <summary>Longest audit note the schema keeps; longer text is truncated, never rejected.</summary>
    public const int MaxNoteLength = 1000;

    private static string? BuildNote(string? note, string? fallback) =>
        string.IsNullOrWhiteSpace(note) ? fallback : string.IsNullOrWhiteSpace(fallback) ? note : $"{note} · {fallback}";
}
