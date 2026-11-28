using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Messaging;
using OptimaFY.InsuffEngine.Persistence;
using OptimaFY.InsuffEngine.Storage;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>
/// Owns the insufficiency lifecycle: the per-customer response window, the seven-attempt follow-up plan,
/// the status machine and the clock that runs inside it. CaseEngine mirrors the status it publishes,
/// never the other way around.
/// </summary>
/// <remarks>
/// The plan is executed here (BRD §6): a due message attempt is handed to the Communication module through
/// <c>notification.requested</c>, a due call is left on the IMT worklist, and every outcome — including the
/// provider's — is written back onto the follow-up log together with the evidence kept against it.
/// </remarks>
public sealed class InsufficiencyService
{
    private readonly InsuffDbContext _db;
    private readonly ISystemClock _clock;
    private readonly IWorkingDayCalendar _calendar;
    private readonly InsufficiencySlaProfileService _profiles;
    private readonly FollowUpNotificationDispatcher _notifications;
    private readonly IFollowUpEvidenceStore _evidence;
    private readonly InsufficiencyOptions _options;
    private readonly ILogger<InsufficiencyService> _logger;

    public InsufficiencyService(
        InsuffDbContext db,
        ISystemClock clock,
        IWorkingDayCalendar calendar,
        InsufficiencySlaProfileService profiles,
        FollowUpNotificationDispatcher notifications,
        IFollowUpEvidenceStore evidence,
        IOptions<InsufficiencyOptions> options,
        ILogger<InsufficiencyService> logger)
    {
        _db = db;
        _clock = clock;
        _calendar = calendar;
        _profiles = profiles;
        _notifications = notifications;
        _evidence = evidence;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Idempotent: called once per case.insufficiency-marked event. The customer's agreement is
    /// resolved here and snapshotted onto the aggregate, so the deadline and the follow-up plan are
    /// fixed from this moment on. The applicant is told immediately by email and SMS (BRD §8).
    /// </summary>
    public async Task<Result<InsufficiencyResponse>> RaiseAsync(
        Guid caseId,
        string referenceNumber,
        InsufficiencyType type,
        string reason,
        string? customerId = null,
        FollowUpContact? contact = null,
        string? ownerAgentId = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var open = await _db.Insufficiencies
            .Include(insufficiency => insufficiency.Attempts)
            .FirstOrDefaultAsync(
                insufficiency => insufficiency.CaseId == caseId && insufficiency.ResolvedAt == null,
                cancellationToken);

        var now = _clock.UtcNow;

        if (open is not null)
        {
            return Result<InsufficiencyResponse>.Ok(Response(open, now));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result<InsufficiencyResponse>.Fail(
                ErrorCodes.ReasonRequired, "An insufficiency needs a reason.");
        }

        var policy = await _profiles.ResolveAsync(customerId, cancellationToken);

        var insufficiency = Insufficiency.Raise(
            caseId, referenceNumber, type, reason, customerId, policy, now, _calendar, contact,
            ownerAgentId, actor);

        var raised = insufficiency.RaiseToApplicant(now, _calendar, actor);

        if (raised.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(raised.Error!);
        }

        _db.Insufficiencies.Add(insufficiency);

        EnqueueRaised(insufficiency, now);
        EnqueueStatus(insufficiency, now);
        EnqueueAttemptScheduled(insufficiency, now);

        var notified = _notifications.DispatchRaised(insufficiency, now);

        if (notified == 0)
        {
            _logger.LogWarning(
                "Insufficiency {InsufficiencyId} for case {CaseId} has no applicant contact; " +
                "the raise notification was not queued",
                insufficiency.Id, insufficiency.CaseId);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    public async Task<Result<InsufficiencyResponse>> RecordAttemptAsync(
        Guid insufficiencyId,
        int attemptNumber,
        AttemptOutcome outcome,
        string performedBy,
        string? notes,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var recorded = insufficiency.RecordAttempt(
            attemptNumber, outcome, performedBy, notes, now, _calendar);

        if (recorded.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(recorded.Error!);
        }

        var attempt = recorded.Value;

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyAttemptRecorded,
            new InsufficiencyAttemptPayload(
                insufficiency.CaseId,
                insufficiency.Id,
                attempt.AttemptNumber,
                attempt.Channel,
                outcome,
                performedBy,
                now,
                insufficiency.AttemptsRemaining),
            now, EventContext.System, insufficiency.CaseId);

        if (insufficiency.NextAttemptDueAt is not null)
        {
            EnqueueAttemptScheduled(insufficiency, now);
        }

        AdvanceAfterAttempt(insufficiency, attempt, now, actor);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>
    /// The telephonic follow-up (BRD §6.3 attempts 3-5): the IMT agent supplies the call details and at
    /// least one image as evidence. Everything is written in one transaction, so a call can never exist
    /// in the log without the proof that was captured with it.
    /// </summary>
    public async Task<Result<InsufficiencyResponse>> RecordCallAsync(
        Guid insufficiencyId,
        int attemptNumber,
        AttemptOutcome outcome,
        string performedBy,
        string? calledNumber,
        int? durationSeconds,
        string? notes,
        IReadOnlyList<EvidenceUpload> evidence,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        if (evidence.Count == 0)
        {
            return Result<InsufficiencyResponse>.Fail(ErrorCodes.ValidationFailed,
                "A telephone follow-up needs at least one evidence image.");
        }

        var check = ValidateEvidence(evidence, imagesOnly: true);

        if (check.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(check.Error!);
        }

        var now = _clock.UtcNow;
        var recorded = insufficiency.RecordCall(
            attemptNumber, outcome, performedBy, calledNumber, durationSeconds, notes, now, _calendar);

        if (recorded.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(recorded.Error!);
        }

        var stored = await StoreEvidenceAsync(insufficiency, attemptNumber, evidence, performedBy, now, cancellationToken);

        if (stored.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(stored.Error!);
        }

        var attempt = recorded.Value;

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyAttemptRecorded,
            new InsufficiencyAttemptPayload(
                insufficiency.CaseId,
                insufficiency.Id,
                attempt.AttemptNumber,
                attempt.Channel,
                outcome,
                performedBy,
                now,
                insufficiency.AttemptsRemaining),
            now, EventContext.System, insufficiency.CaseId);

        if (insufficiency.NextAttemptDueAt is not null)
        {
            EnqueueAttemptScheduled(insufficiency, now);
        }

        AdvanceAfterAttempt(insufficiency, attempt, now, actor);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>
    /// Records the provider outcome of an automated attempt (email, SMS, WhatsApp) — the second half of
    /// the loop that started on the sweep. The notification id, the provider reference and any error end
    /// up on the follow-up log, and the next attempt is scheduled from this contact.
    /// </summary>
    public async Task<bool> RecordNotificationOutcomeAsync(
        Guid caseId,
        int attemptNumber,
        Guid notificationId,
        bool delivered,
        string? providerMessageId,
        string? error,
        CancellationToken cancellationToken = default)
    {
        var insufficiency = await _db.Insufficiencies
            .Include(item => item.Attempts)
            .FirstOrDefaultAsync(
                item => item.CaseId == caseId && item.ResolvedAt == null, cancellationToken);

        if (insufficiency is null)
        {
            return false;
        }

        var now = _clock.UtcNow;
        var recorded = insufficiency.RecordNotificationOutcome(
            attemptNumber, notificationId, delivered, providerMessageId, error, now, _calendar);

        if (recorded.IsFailure)
        {
            return false;
        }

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyAttemptRecorded,
            new InsufficiencyAttemptPayload(
                insufficiency.CaseId,
                insufficiency.Id,
                attemptNumber,
                recorded.Value.Channel,
                recorded.Value.Outcome ?? AttemptOutcome.Sent,
                recorded.Value.PerformedBy ?? "notification-engine",
                now,
                insufficiency.AttemptsRemaining),
            now, EventContext.System, insufficiency.CaseId);

        if (insufficiency.NextAttemptDueAt is not null)
        {
            EnqueueAttemptScheduled(insufficiency, now);
        }

        AdvanceAfterAttempt(insufficiency, recorded.Value, now);

        await _db.SaveChangesAsync(cancellationToken);

        return true;
    }

    /// <summary>The follow-up log: the plan, every attempt and the evidence kept against it.</summary>
    public async Task<Result<InsufficiencyFollowUpLogResponse>> GetFollowUpLogAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        return insufficiency is null
            ? Result<InsufficiencyFollowUpLogResponse>.Fail(error!)
            : Result<InsufficiencyFollowUpLogResponse>.Ok(InsufficiencyFollowUpLogResponse.From(insufficiency));
    }

    /// <summary>
    /// Adds evidence to an attempt that already happened — the applicant sending the document after a
    /// call, or an agent filing the screenshot of a WhatsApp thread.
    /// </summary>
    public async Task<Result<InsufficiencyAttemptResponse>> AttachEvidenceAsync(
        Guid insufficiencyId,
        int attemptNumber,
        IReadOnlyList<EvidenceUpload> evidence,
        string uploadedBy,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyAttemptResponse>.Fail(error!);
        }

        if (evidence.Count == 0)
        {
            return Result<InsufficiencyAttemptResponse>.Fail(
                ErrorCodes.ValidationFailed, "No evidence file was supplied.");
        }

        var check = ValidateEvidence(evidence, imagesOnly: false);

        if (check.IsFailure)
        {
            return Result<InsufficiencyAttemptResponse>.Fail(check.Error!);
        }

        var now = _clock.UtcNow;
        var stored = await StoreEvidenceAsync(insufficiency, attemptNumber, evidence, uploadedBy, now, cancellationToken);

        if (stored.IsFailure)
        {
            return Result<InsufficiencyAttemptResponse>.Fail(stored.Error!);
        }

        await _db.SaveChangesAsync(cancellationToken);

        var attempt = insufficiency.AttemptFor(attemptNumber)!;

        return Result<InsufficiencyAttemptResponse>.Ok(InsufficiencyAttemptResponse.From(attempt));
    }

    /// <summary>Opens one evidence file for download; the caller streams and disposes it.</summary>
    public async Task<Result<(FollowUpEvidence Evidence, Stream Content)>> OpenEvidenceAsync(
        Guid insufficiencyId,
        int attemptNumber,
        Guid evidenceId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<(FollowUpEvidence, Stream)>.Fail(error!);
        }

        var evidence = insufficiency.AttemptFor(attemptNumber)?.Evidence
            .FirstOrDefault(item => item.Id == evidenceId);

        if (evidence is null)
        {
            return Result<(FollowUpEvidence, Stream)>.Fail(ErrorCodes.NotFound,
                $"Evidence {evidenceId} is not attached to attempt {attemptNumber}.");
        }

        var stream = _evidence.OpenRead(evidence.StoragePath);

        return stream is null
            ? Result<(FollowUpEvidence, Stream)>.Fail(ErrorCodes.NotFound,
                $"Evidence {evidenceId} is no longer on disk.")
            : Result<(FollowUpEvidence, Stream)>.Ok((evidence, stream));
    }

    public async Task<Result<InsufficiencyResponse>> IssueFollowUpAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var result = insufficiency.IssueFollowUp(now, _calendar, actor);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>Moves an open insufficiency to "response received" (applicant submitted corrections).</summary>
    public async Task RecordResponseIfOpenAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, _) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null || !insufficiency.IsOpen)
        {
            return;
        }

        var now = _clock.UtcNow;

        if (insufficiency.RecordResponse(now, _calendar, actor).IsFailure)
        {
            return;
        }

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Corrections were rejected: the clock resumes with the days that were left, the suspended attempts
    /// re-arm, and the applicant is told by email and SMS (BRD §6.4 / §8).
    /// </summary>
    public async Task ResumeIfPausedAsync(
        Guid insufficiencyId,
        string? reason = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, _) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null || !insufficiency.IsOpen)
        {
            return;
        }

        var now = _clock.UtcNow;

        if (!insufficiency.ResumeClock(now))
        {
            return;
        }

        insufficiency.ResumeSuspendedAttempts(_calendar, now);

        _notifications.DispatchCorrectionsRejected(insufficiency, reason, now);

        if (insufficiency.NextAttemptDueAt is not null)
        {
            EnqueueAttemptScheduled(insufficiency, now);
        }

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result<InsufficiencyResponse>> ResolveAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;

        if (insufficiency.Status != InsufficiencyStatusId.ResponseReceived)
        {
            var response = insufficiency.RecordResponse(now, _calendar, actor);

            if (response.IsFailure)
            {
                return Result<InsufficiencyResponse>.Fail(response.Error!);
            }
        }

        var resolved = insufficiency.Resolve(now, _calendar, actor);

        if (resolved.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(resolved.Error!);
        }

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyResolved,
            Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>Applicant rejected the shortcomings as out of scope; the case returns to the agent.</summary>
    public async Task<Result<InsufficiencyResponse>> ReturnAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var result = insufficiency.Return(now, _calendar, actor);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyReturned,
            Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }
    /// <summary>
    /// Escalation path (Elsa calls it, the sweep can too): closes the plan as "fulfilment
    /// unsuccessful" once the window elapsed or the seven attempts ran out.
    /// </summary>
    public async Task<Result<InsufficiencyResponse>> ExpireAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var clock = insufficiency.ReadClock(now, _calendar);

        if (!clock.Expired && insufficiency.AttemptCount < InsufficiencyPlan.MaxAttempts)
        {
            return Result<InsufficiencyResponse>.Fail(ErrorCodes.InsufficiencyNotDue,
                "The response window is still open.");
        }

        // BRD §6.5: an expired window leaves the IMT queue; a plan that ran out of attempts but still has
        // time left is an unsuccessful fulfilment, not a QA handover.
        var result = clock.Expired
            ? insufficiency.HandOverToQa(now, _calendar, actor)
            : insufficiency.MarkFulfilmentUnsuccessful(now, _calendar, actor);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        EnqueueClosure(insufficiency, now);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>
    /// BRD §6.5: hand the case to QA before the window runs out (a team leader may do this early).
    /// The IMT queue drops the case and the QA desk picks it up.
    /// </summary>
    public async Task<Result<InsufficiencyResponse>> HandOverToQaAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var result = insufficiency.HandOverToQa(now, _calendar, actor);

        if (result.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(result.Error!);
        }

        EnqueueClosure(insufficiency, now);

        EnqueueStatus(insufficiency, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    // --- Triage: assignment and operator mark (deliberately outside the eight-status lifecycle) ---

    /// <summary>
    /// Puts the gap in an agent's queue, or moves it to another agent. Assignment is a desk concept: it
    /// never changes the status, and a closed item can still be moved so the trail shows who worked it.
    /// </summary>
    public async Task<Result<InsufficiencyResponse>> AssignAsync(
        Guid insufficiencyId,
        string agentId,
        string? note = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var assigned = insufficiency.Assign(agentId, actor ?? "system", now, note);

        if (assigned.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(assigned.Error!);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>Drops the assignment and puts the gap back in the shared IMT queue.</summary>
    public async Task<Result<InsufficiencyResponse>> ClearAssignmentAsync(
        Guid insufficiencyId,
        string? note = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var cleared = insufficiency.ClearAssignment(actor ?? "system", now, note);

        if (cleared.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(cleared.Error!);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>
    /// Marks the gap as acknowledged, under review or flagged. The mark is triage, not lifecycle: the status
    /// the applicant sees does not move, and the reason is kept on the item and in the audit trail.
    /// </summary>
    public async Task<Result<InsufficiencyResponse>> SetMarkAsync(
        Guid insufficiencyId,
        InsufficiencyMark mark,
        string? note = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var marked = insufficiency.SetMark(mark, actor ?? "system", now, note);

        if (marked.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(marked.Error!);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    /// <summary>Removes the mark; the note that came with it stays in the trail.</summary>
    public async Task<Result<InsufficiencyResponse>> ClearMarkAsync(
        Guid insufficiencyId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;
        var cleared = insufficiency.ClearMark(actor ?? "system", now);

        if (cleared.IsFailure)
        {
            return Result<InsufficiencyResponse>.Fail(cleared.Error!);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencyResponse>.Ok(Response(insufficiency, now));
    }

    public async Task<Result<InsufficiencyResponse>> GetAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        return insufficiency is null
            ? Result<InsufficiencyResponse>.Fail(error!)
            : Result<InsufficiencyResponse>.Ok(Response(insufficiency, _clock.UtcNow));
    }

    public async Task<IReadOnlyList<InsufficiencyResponse>> ListForCaseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var insufficiencies = await _db.Insufficiencies
            .AsNoTracking()
            .Include(item => item.Attempts)
            .Where(item => item.CaseId == caseId)
            .OrderBy(item => item.RaisedAt)
            .ToArrayAsync(cancellationToken);

        return insufficiencies.Select(item => Response(item, now)).ToArray();
    }

    /// <summary>Live clock for one insufficiency: remaining working days/hours, band and next attempt.</summary>
    public async Task<Result<InsufficiencyClockResponse>> GetClockAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken = default)
    {
        var (insufficiency, error) = await LoadAsync(insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyClockResponse>.Fail(error!);
        }

        var now = _clock.UtcNow;

        return Result<InsufficiencyClockResponse>.Ok(
            InsufficiencyClockResponse.From(insufficiency, insufficiency.ReadClock(now, _calendar)));
    }

    /// <summary>
    /// Every clock the worklist shows, most urgent first. Open insufficiencies only by default: a
    /// closed clock has no remaining time to act on.
    /// </summary>
    public async Task<IReadOnlyList<InsufficiencyClockResponse>> ListClocksAsync(
        string? customerId = null,
        bool includeClosed = false,
        CancellationToken cancellationToken = default)
    {
        var key = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);
        var now = _clock.UtcNow;

        var query = _db.Insufficiencies
            .AsNoTracking()
            .Include(item => item.Attempts)
            .AsQueryable();

        if (key.Length > 0)
        {
            query = query.Where(item => item.CustomerId == key);
        }

        if (!includeClosed)
        {
            query = query.Where(item => item.ResolvedAt == null);
        }

        var insufficiencies = await query.ToArrayAsync(cancellationToken);

        return insufficiencies
            .Select(item => InsufficiencyClockResponse.From(item, item.ReadClock(now, _calendar)))
            .OrderBy(clock => clock.RemainingWorkingDays)
            .ThenBy(clock => clock.WindowEndsAt)
            .ToArray();
    }

    /// <summary>
    /// The IMT worklist: one page of insufficiencies with the live clock, the owner and the mark. Some
    /// filters reach into derived values (band, remaining working days, next channel) that EF cannot
    /// translate, so the matching rows are loaded — capped by <see cref="InsufficiencyOptions.MaxWorklistRows"/>
    /// — and finished in memory; a response that hits the cap reports <c>truncated: true</c>.
    /// </summary>
    public async Task<InsufficiencyListResponse> ListAsync(
        InsufficiencyListQuery query,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var cap = _options.MaxWorklistRows <= 0 ? 1000 : _options.MaxWorklistRows;

        var source = _db.Insufficiencies
            .AsNoTracking()
            .Include(item => item.Attempts)
            .AsQueryable();

        if (query.CaseId is { } caseId)
        {
            source = source.Where(item => item.CaseId == caseId);
        }

        if (query.CustomerId is { } customerId)
        {
            var key = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);
            source = source.Where(item => item.CustomerId == key);
        }

        if (query.ReferenceNumber is { } reference)
        {
            source = source.Where(item => item.ReferenceNumber.Contains(reference));
        }

        if (query.AssignedTo is { } assignedTo)
        {
            source = source.Where(item => item.AssignedTo == assignedTo);
        }

        if (query.Unassigned == true)
        {
            source = source.Where(item => item.AssignedTo == null);
        }

        if (query.Open == true)
        {
            source = source.Where(item => item.ResolvedAt == null);
        }
        else if (query.Open == false)
        {
            source = source.Where(item => item.ResolvedAt != null);
        }

        if (query.RaisedFrom is { } raisedFrom)
        {
            var from = StartOfDay(raisedFrom);
            source = source.Where(item => item.RaisedAt >= from);
        }

        if (query.RaisedTo is { } raisedTo)
        {
            var until = StartOfDay(raisedTo.AddDays(1));
            source = source.Where(item => item.RaisedAt < until);
        }

        if (query.DueFrom is { } dueFrom)
        {
            var from = StartOfDay(dueFrom);
            source = source.Where(item => item.WindowEndsAt >= from);
        }

        if (query.DueTo is { } dueTo)
        {
            var until = StartOfDay(dueTo.AddDays(1));
            source = source.Where(item => item.WindowEndsAt < until);
        }

        // Newest first keeps the evaluated slice representative when the table is larger than the cap; the
        // requested sort is then applied to the rows that were evaluated.
        var loaded = await source
            .OrderByDescending(item => item.RaisedAt)
            .Take(cap + 1)
            .ToArrayAsync(cancellationToken);

        var truncated = loaded.Length > cap;
        var evaluated = truncated ? loaded[..cap] : loaded;

        var rows = evaluated
            .Select(item => InsufficiencyListItemResponse.From(item, now, _calendar))
            .Where(row => Matches(query, row))
            .ToArray();

        rows = Sort(query, rows);

        var totals = Totals(rows);
        var unpaged = query.All || query.PageSize == 0;
        var maxPageSize = _options.MaxPageSize <= 0 ? 200 : _options.MaxPageSize;
        var pageSize = unpaged
            ? rows.Length
            : Math.Clamp(query.PageSize ?? _options.DefaultPageSize, 1, maxPageSize);
        var page = unpaged ? 1 : Math.Max(1, query.Page ?? 1);
        var items = unpaged ? rows : rows.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        var totalPages = pageSize <= 0
            ? (rows.Length == 0 ? 0 : 1)
            : (int)Math.Ceiling(rows.Length / (double)pageSize);

        return new InsufficiencyListResponse(
            items,
            page,
            pageSize,
            rows.Length,
            totalPages,
            HasMore: page < totalPages,
            Unpaged: unpaged,
            Truncated: truncated,
            totals);
    }

    /// <summary>
    /// The 360 view of one insufficiency: the aggregate, what to do next and the head of the audit trail.
    /// The attempts carry their evidence metadata, so the screen does not need a second round trip.
    /// </summary>
    public async Task<Result<InsufficiencyDetailResponse>> GetDetailAsync(
        Guid insufficiencyId,
        int? auditPageSize = null,
        CancellationToken cancellationToken = default)
    {
        var insufficiency = await _db.Insufficiencies
            .AsNoTracking()
            .Include(item => item.Attempts)
            .ThenInclude(attempt => attempt.Evidence)
            .FirstOrDefaultAsync(item => item.Id == insufficiencyId, cancellationToken);

        if (insufficiency is null)
        {
            return Result<InsufficiencyDetailResponse>.Fail(ErrorCodes.InsufficiencyNotFound,
                $"Insufficiency {insufficiencyId} does not exist.");
        }

        var now = _clock.UtcNow;
        var clock = insufficiency.ReadClock(now, _calendar);

        var audit = await ReadAuditAsync(
            insufficiency.Id,
            insufficiency.CaseId,
            new InsufficiencyAuditQuery { PageSize = auditPageSize ?? _options.DefaultAuditPageSize },
            cancellationToken);

        return Result<InsufficiencyDetailResponse>.Ok(new InsufficiencyDetailResponse(
            Response(insufficiency, now),
            InsufficiencyNextActions.For(insufficiency, clock, now),
            audit));
    }

    /// <summary>
    /// One page of the append-only audit trail, oldest line first. Nothing here mutates: the trail is written
    /// by the aggregate inside the same transaction as the change it describes.
    /// </summary>
    public async Task<Result<InsufficiencyAuditTrailResponse>> GetAuditTrailAsync(
        Guid insufficiencyId,
        InsufficiencyAuditQuery query,
        CancellationToken cancellationToken = default)
    {
        var found = await _db.Insufficiencies
            .AsNoTracking()
            .Where(item => item.Id == insufficiencyId)
            .Select(item => new { item.CaseId })
            .FirstOrDefaultAsync(cancellationToken);

        if (found is null)
        {
            return Result<InsufficiencyAuditTrailResponse>.Fail(ErrorCodes.InsufficiencyNotFound,
                $"Insufficiency {insufficiencyId} does not exist.");
        }

        var trail = await ReadAuditAsync(insufficiencyId, found.CaseId, query, cancellationToken);

        return Result<InsufficiencyAuditTrailResponse>.Ok(trail);
    }

    /// <summary>
    /// One pass over every open clock. This is what makes the clock "always running": bands move,
    /// deadlines escalate and due attempts are announced even when nobody opens a screen.
    /// </summary>
    public async Task<InsufficiencySweepResult> SweepAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var batch = _options.SweepBatchSize <= 0 ? 500 : _options.SweepBatchSize;

        var open = await _db.Insufficiencies
            .Include(item => item.Attempts)
            .Where(item => item.ResolvedAt == null)
            .OrderBy(item => item.WindowEndsAt)
            .Take(batch)
            .ToArrayAsync(cancellationToken);

        var bandChanges = 0;
        var expired = 0;
        var attemptsDue = 0;
        var notifications = 0;

        foreach (var insufficiency in open)
        {
            var evaluation = insufficiency.Evaluate(now, _calendar);

            if (evaluation.BandChanged)
            {
                _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencySlaBandChanged,
                    Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);

                bandChanges++;
            }

            if (insufficiency.TryClaimAttemptNotice(now) && insufficiency.NextAttemptNumber is { } nextNumber)
            {
                var plan = InsufficiencyPlan.For(nextNumber, insufficiency.FollowUpChannels);

                _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyAttemptDue,
                    new InsufficiencyAttemptDuePayload(
                        insufficiency.CaseId,
                        insufficiency.Id,
                        insufficiency.CustomerId,
                        nextNumber,
                        plan.Channel,
                        insufficiency.NextAttemptDueAt ?? now,
                        insufficiency.WindowEndsAt,
                        evaluation.Clock.RemainingWorkingDays,
                        insufficiency.AttemptsRemaining),
                    now, EventContext.System, insufficiency.CaseId);

                attemptsDue++;

                // The plan executes itself: a message attempt goes to the Communication module, which owns
                // the templates and the transports for email, SMS and WhatsApp. A call attempt stays on the
                // worklist — an IMT agent performs it and records the call details with its evidence.
                if (_notifications.DispatchAttempt(insufficiency, nextNumber, now))
                {
                    insufficiency.MarkNotified(
                        nextNumber,
                        insufficiency.Contact.For(plan.Channel),
                        FollowUpNotificationDispatcher.AttemptTemplate(nextNumber),
                        now);

                    notifications++;
                }
                else if (plan.Channel.IsMessage())
                {
                    _logger.LogWarning(
                        "Attempt {Attempt} of insufficiency {InsufficiencyId} is a {Channel} follow-up but " +
                        "no applicant contact is on file; it stays on the IMT worklist",
                        nextNumber, insufficiency.Id, plan.Channel);
                }
            }

            if (!evaluation.Expired || !insufficiency.IsOpen)
            {
                continue;
            }

            // BRD §6.5: the window elapsed, so the case is handed to QA and the team leader is told.
            var handedOver = insufficiency.HandOverToQa(now, _calendar);

            if (handedOver.IsFailure)
            {
                continue;
            }

            expired++;

            EnqueueClosure(insufficiency, now);
            EnqueueStatus(insufficiency, now);
        }

        if (bandChanges + expired + attemptsDue + notifications > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new InsufficiencySweepResult(open.Length, bandChanges, expired, attemptsDue, expired, notifications);
    }

    /// <summary>Reads one page of the append-only trail; the caller has already resolved the insufficiency.</summary>
    private async Task<InsufficiencyAuditTrailResponse> ReadAuditAsync(
        Guid insufficiencyId,
        Guid caseId,
        InsufficiencyAuditQuery query,
        CancellationToken cancellationToken)
    {
        var source = _db.AuditTrail
            .AsNoTracking()
            .Where(entry => entry.InsufficiencyId == insufficiencyId);

        if (query.Actions is { Count: > 0 } actions)
        {
            var wanted = actions.ToArray();
            source = source.Where(entry => wanted.Contains(entry.Action));
        }

        if (query.From is { } from)
        {
            source = source.Where(entry => entry.OccurredAt >= from);
        }

        if (query.To is { } to)
        {
            source = source.Where(entry => entry.OccurredAt <= to);
        }

        var total = await source.CountAsync(cancellationToken);
        var unpaged = query.All || query.PageSize == 0;
        var maxPageSize = _options.MaxPageSize <= 0 ? 200 : _options.MaxPageSize;
        var pageSize = unpaged
            ? total
            : Math.Clamp(query.PageSize ?? _options.DefaultAuditPageSize, 1, maxPageSize);
        var page = unpaged ? 1 : Math.Max(1, query.Page ?? 1);
        var totalPages = pageSize <= 0 ? (total == 0 ? 0 : 1) : (int)Math.Ceiling(total / (double)pageSize);

        // Oldest first: the order the trail was written, and the order a reviewer reads it in.
        var ordered = source.OrderBy(entry => entry.OccurredAt).ThenBy(entry => entry.Id);
        var entries = unpaged
            ? await ordered.ToArrayAsync(cancellationToken)
            : await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(cancellationToken);

        var hasMore = page < totalPages;

        return new InsufficiencyAuditTrailResponse(
            insufficiencyId,
            caseId,
            total,
            page,
            pageSize,
            totalPages,
            hasMore,
            unpaged,
            // Truncated == "more lines matched than this response carries": identical to HasMore here,
            // because the trail is never capped server-side (Unpaged reads simply carry everything).
            Truncated: hasMore,
            Entries: entries.Select(InsufficiencyAuditEntryResponse.From).ToArray());
    }

    /// <summary>The in-memory half of the worklist filters: the values only the clock can produce.</summary>
    private static bool Matches(InsufficiencyListQuery query, InsufficiencyListItemResponse row)
    {
        var raised = DateOnly.FromDateTime(row.RaisedAt.UtcDateTime);
        var due = DateOnly.FromDateTime(row.WindowEndsAt.UtcDateTime);

        return (query.Statuses is null || query.Statuses.Contains(row.Status))
            && (query.Bands is null || query.Bands.Contains(row.Band))
            && (query.Types is null || query.Types.Contains(row.Type))
            && (query.Marks is null || query.Marks.Contains(row.Mark))
            && (query.Channels is null
                || (row.NextAttemptChannel is { } channel && query.Channels.Contains(channel)))
            && (query.RaisedFrom is not { } raisedFrom || raised >= raisedFrom)
            && (query.RaisedTo is not { } raisedTo || raised <= raisedTo)
            && (query.DueFrom is not { } dueFrom || due >= dueFrom)
            && (query.DueTo is not { } dueTo || due <= dueTo);
    }

    private static InsufficiencyListItemResponse[] Sort(
        InsufficiencyListQuery query,
        InsufficiencyListItemResponse[] rows) => query.Sort switch
        {
            InsufficiencySortField.DueDate => Ordered(rows, row => row.WindowEndsAt, query.Descending),
            InsufficiencySortField.RemainingDays => Ordered(rows, row => row.RemainingWorkingDays, query.Descending),
            InsufficiencySortField.ReferenceNumber => Ordered(rows, row => row.ReferenceNumber, query.Descending),
            InsufficiencySortField.Status => Ordered(rows, row => row.Status, query.Descending),
            InsufficiencySortField.LastEvaluatedAt => Ordered(rows, row => row.LastEvaluatedAt, query.Descending),
            _ => Ordered(rows, row => row.RaisedAt, query.Descending),
        };

    /// <summary>Stable order: equal keys fall back to the id, so paging never repeats or skips a row.</summary>
    private static InsufficiencyListItemResponse[] Ordered<TKey>(
        IEnumerable<InsufficiencyListItemResponse> rows,
        Func<InsufficiencyListItemResponse, TKey> key,
        bool descending) =>
        (descending ? rows.OrderByDescending(key) : rows.OrderBy(key))
        .ThenBy(row => row.Id)
        .ToArray();

    /// <summary>Dashboard chips: the evaluated set counted per band and per status (zero counts included).</summary>
    private static InsufficiencyListTotalsResponse Totals(IReadOnlyList<InsufficiencyListItemResponse> rows) => new(
        rows.Count,
        rows.Count(row => row.IsOpen),
        rows.Count(row => row.WindowExpired),
        rows.Count(row => row.AssignedTo is null),
        rows.Count(row => row.Mark != InsufficiencyMark.None),
        Enum.GetValues<SlaBand>().ToDictionary(
            band => band.ToString(),
            band => rows.Count(row => row.Band == band)),
        Enum.GetValues<InsufficiencyStatusId>().ToDictionary(
            status => status.ToString(),
            status => rows.Count(row => row.Status == status)));

    /// <summary>A calendar date as the UTC instant it starts at; the clock is UTC everywhere.</summary>
    private static DateTimeOffset StartOfDay(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private async Task<(Insufficiency? Insufficiency, AppError? Error)> LoadAsync(
        Guid insufficiencyId,
        CancellationToken cancellationToken)
    {
        var insuff = await _db.Insufficiencies
            .Include(item => item.Attempts)
            .FirstOrDefaultAsync(item => item.Id == insufficiencyId, cancellationToken);

        return insuff is null
            ? (null, AppError.Create(ErrorCodes.InsufficiencyNotFound,
                $"Insufficiency {insufficiencyId} does not exist."))
            : (insuff, null);
    }

    private InsufficiencyResponse Response(Insufficiency insufficiency, DateTimeOffset now) =>
        InsufficiencyResponse.From(insufficiency, now, _calendar);

    private void EnqueueRaised(Insufficiency insufficiency, DateTimeOffset now) =>
        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyRaised,
            Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);

    private void EnqueueStatus(Insufficiency insufficiency, DateTimeOffset now) =>
        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyStatusChanged,
            Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);

    private void EnqueueAttemptScheduled(Insufficiency insufficiency, DateTimeOffset now)
    {
        if (insufficiency.NextAttemptNumber is not { } nextNumber || insufficiency.NextAttemptDueAt is null)
        {
            return;
        }

        var plan = InsufficiencyPlan.For(nextNumber);

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyAttemptScheduled,
            new InsufficiencyAttemptDuePayload(
                insufficiency.CaseId,
                insufficiency.Id,
                insufficiency.CustomerId,
                nextNumber,
                plan.Channel,
                insufficiency.NextAttemptDueAt.Value,
                insufficiency.WindowEndsAt,
                insufficiency.ReadClock(now, _calendar).RemainingWorkingDays,
                insufficiency.AttemptsRemaining),
            now, EventContext.System, insufficiency.CaseId);
    }

    /// <summary>
    /// The consequences of a performed attempt, shared by every recording path: a promise to submit moves
    /// the case to "response received", and the seventh contact closes the plan as unsuccessful.
    /// </summary>
    private void AdvanceAfterAttempt(
        Insufficiency insufficiency,
        InsufficiencyAttempt attempt,
        DateTimeOffset now,
        string? actor = null)
    {
        if (attempt.Outcome is AttemptOutcome.Answered or AttemptOutcome.PromisedToSubmit
            && insufficiency.Status is InsufficiencyStatusId.RaisedToApplicant or InsufficiencyStatusId.FollowUp1Issued)
        {
            // A promised or answered contact moves the window into "response received" (and the plan
            // suspends with it until the corrections are decided).
            insufficiency.RecordResponse(now, _calendar, actor);
            EnqueueStatus(insufficiency, now);
        }
        else if (attempt.AttemptNumber >= InsufficiencyPlan.MaxAttempts)
        {
            insufficiency.MarkFulfilmentUnsuccessful(now, _calendar, actor);
            EnqueueStatus(insufficiency, now);
        }
    }

    /// <summary>
    /// Publishes the end of the response window: the event CaseEngine/IMS react to, plus the message to the
    /// team leader (BRD §8).
    /// </summary>
    private void EnqueueClosure(Insufficiency insufficiency, DateTimeOffset now)
    {
        var handedToQa = insufficiency.Status == InsufficiencyStatusId.HandedToQa;

        _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyWindowExpired,
            Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);

        if (handedToQa)
        {
            _db.Enqueue(Topics.InsuffEvents, EventTypes.InsufficiencyHandedToQa,
                Payload(insufficiency, now), now, EventContext.System, insufficiency.CaseId);
        }

        if (_notifications.DispatchWindowExpired(insufficiency, _options.EscalationRecipient, now))
        {
            return;
        }

        _logger.LogInformation(
            "Insufficiency {InsufficiencyId} closed as {Status} without an escalation recipient configured",
            insufficiency.Id, insufficiency.Status);
    }

    private Result<bool> ValidateEvidence(IReadOnlyList<EvidenceUpload> uploads, bool imagesOnly)
    {
        foreach (var upload in uploads)
        {
            var validated = _evidence.Validate(upload.FileName, upload.ContentType, upload.Length);

            if (validated.IsFailure)
            {
                return Result<bool>.Fail(validated.Error!);
            }

            if (imagesOnly && !(upload.ContentType ?? string.Empty).StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return Result<bool>.Fail(ErrorCodes.DocumentTypeNotAllowed,
                    "A telephone follow-up is evidenced by an image (JPEG, PNG or WebP).");
            }
        }

        return Result<bool>.Ok(true);
    }

    /// <summary>Writes every upload to the store and attaches it to the attempt.</summary>
    private async Task<Result<bool>> StoreEvidenceAsync(
        Insufficiency insufficiency,
        int attemptNumber,
        IReadOnlyList<EvidenceUpload> uploads,
        string uploadedBy,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        foreach (var upload in uploads)
        {
            using var content = upload.Content;

            var saved = await _evidence.SaveAsync(
                insufficiency.Id, upload.FileName, upload.ContentType ?? string.Empty, content, cancellationToken);

            if (saved.IsFailure)
            {
                return Result<bool>.Fail(saved.Error!);
            }

            var attached = insufficiency.AttachEvidence(
                attemptNumber,
                new FollowUpEvidence
                {
                    FileName = saved.Value.FileName,
                    ContentType = saved.Value.ContentType,
                    SizeBytes = saved.Value.SizeBytes,
                    StoragePath = saved.Value.StoragePath,
                    Notes = upload.Notes,
                },
                uploadedBy,
                now,
                _options.MaxEvidencePerAttempt);

            if (attached.IsFailure)
            {
                return Result<bool>.Fail(attached.Error!);
            }
        }

        return Result<bool>.Ok(true);
    }

    private InsufficiencyEventPayload Payload(Insufficiency insufficiency, DateTimeOffset now)
    {
        var clock = insufficiency.ReadClock(now, _calendar);

        return new InsufficiencyEventPayload(
            insufficiency.CaseId,
            insufficiency.Id,
            insufficiency.CustomerId,
            insufficiency.Type,
            insufficiency.Status,
            clock.Band,
            clock.State,
            clock.ElapsedWorkingDays,
            clock.RemainingWorkingDays,
            insufficiency.AttemptCount,
            insufficiency.NextAttemptDueAt,
            insufficiency.WindowEndsAt,
            insufficiency.Reason);
    }
}

/// <summary>
/// One file handed to the engine for storage. The API layer opens the stream from the multipart body; the
/// engine validates, stores and disposes it.
/// </summary>
public sealed record EvidenceUpload(
    string FileName,
    string? ContentType,
    long Length,
    Stream Content,
    string? Notes = null);
