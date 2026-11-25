using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Time;

namespace OptimaFY.InsuffEngine.Domain;

/// <summary>One of the seven contact attempts (BRD §6.3).</summary>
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
}

/// <summary>
/// The insufficiency aggregate: eight statuses, seven scheduled attempts and the 21 working day
/// response window. Working-time arithmetic is delegated to <see cref="IWorkingDayCalendar"/>.
/// </summary>
public sealed class Insufficiency
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; private set; }

    public string ReferenceNumber { get; private set; } = string.Empty;

    public InsufficiencyType Type { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public InsufficiencyStatusId Status { get; private set; }

    public string SlaBand { get; private set; } = string.Empty;

    public DateTimeOffset RaisedAt { get; private set; }

    public DateTimeOffset WindowStartedAt { get; private set; }

    /// <summary>21 working days after the raise; the window is suspended while corrections are reviewed.</summary>
    public DateTimeOffset WindowEndsAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset? NextAttemptDueAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public List<InsufficiencyAttempt> Attempts { get; private set; } = [];

    public bool IsOpen => !InsufficiencyPlan.IsTerminal(Status);

    public static Insufficiency Raise(
        Guid caseId,
        string referenceNumber,
        InsufficiencyType type,
        string reason,
        DateTimeOffset now,
        IWorkingDayCalendar calendar)
    {
        var insufficiency = new Insufficiency
        {
            CaseId = caseId,
            ReferenceNumber = referenceNumber,
            Type = type,
            Reason = reason,
            Status = InsufficiencyStatusId.Identified,
            RaisedAt = now,
            WindowStartedAt = calendar.NextWorkingMoment(now),
            SlaBand = "raised",
        };

        insufficiency.WindowEndsAt = calendar.AddWorkingDays(
            insufficiency.WindowStartedAt, InsufficiencyPlan.ResponseWindowWorkingDays);

        insufficiency.ScheduleNextAttempt(calendar, now);

        return insufficiency;
    }

    public Result RaiseToApplicant(DateTimeOffset now) =>
        Transition(InsufficiencyStatusId.RaisedToApplicant, now);

    public Result RecordResponse(DateTimeOffset now) =>
        Transition(InsufficiencyStatusId.ResponseReceived, now);

    public Result Resolve(DateTimeOffset now)
    {
        var result = Transition(InsufficiencyStatusId.Resolved, now);

        if (result.IsSuccess)
        {
            ResolvedAt = now;
        }

        return result;
    }

    public Result Return(DateTimeOffset now) => Transition(InsufficiencyStatusId.Returned, now);

    public Result MarkFulfilmentUnsuccessful(DateTimeOffset now) =>
        Transition(InsufficiencyStatusId.FulfilmentUnsuccessful, now);

    /// <summary>Issues the next follow-up in the plan (Follow Up 1 / Follow Up 2).</summary>
    public Result IssueFollowUp(DateTimeOffset now)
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
            : Transition(next.Value, now);
    }

    /// <summary>Records an attempt; attempts must be performed in plan order.</summary>
    public Result<InsufficiencyAttempt> RecordAttempt(
        int attemptNumber,
        AttemptOutcome outcome,
        string performedBy,
        string? notes,
        DateTimeOffset now)
    {
        if (!IsOpen)
        {
            return Result<InsufficiencyAttempt>.Fail(
                ErrorCodes.InsufficiencyClosed, "A closed insufficiency cannot receive attempts.");
        }

        var expected = AttemptCount + 1;

        if (attemptNumber != expected)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.AttemptOutOfSequence,
                $"Attempt {expected} is the next one in the plan, not {attemptNumber}.");
        }

        var plan = InsufficiencyPlan.For(attemptNumber);

        if (plan.Channel is AttemptChannel.Email or AttemptChannel.Sms && outcome == AttemptOutcome.Answered)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.ValidationFailed,
                $"Attempt {attemptNumber} is a {plan.Channel} attempt; 'Answered' is only valid for calls.");
        }

        var attempt = Attempts.FirstOrDefault(a => a.AttemptNumber == attemptNumber);

        if (attempt is not null && attempt.Status == AttemptStatus.Performed)
        {
            return Result<InsufficiencyAttempt>.Fail(ErrorCodes.AttemptAlreadyPerformed,
                $"Attempt {attemptNumber} has already been recorded.");
        }

        attempt ??= new InsufficiencyAttempt
        {
            InsufficiencyId = Id,
            AttemptNumber = attemptNumber,
            Channel = plan.Channel,
        };

        attempt.Status = AttemptStatus.Performed;
        attempt.Outcome = outcome;
        attempt.PerformedAt = now;
        attempt.PerformedBy = performedBy;
        attempt.Notes = notes;
        attempt.ScheduledFor ??= now;

        if (!Attempts.Contains(attempt))
        {
            Attempts.Add(attempt);
        }

        AttemptCount = attemptNumber;

        if (AttemptCount >= InsufficiencyPlan.MaxAttempts && Status != InsufficiencyStatusId.ResponseReceived)
        {
            NextAttemptDueAt = null;
        }

        return Result<InsufficiencyAttempt>.Ok(attempt);
    }

    /// <summary>Queues the next planned attempt at the working-day offset of the plan.</summary>
    public void ScheduleNextAttempt(IWorkingDayCalendar? calendar, DateTimeOffset now)
    {
        if (AttemptCount >= InsufficiencyPlan.MaxAttempts)
        {
            NextAttemptDueAt = null;
            return;
        }

        var nextNumber = AttemptCount + 1;
        var plan = InsufficiencyPlan.For(nextNumber);

        NextAttemptDueAt = calendar is not null
            ? calendar.AddWorkingDays(WindowStartedAt, plan.OffsetWorkingDays)
            : now.AddDays(plan.OffsetWorkingDays);

        if (Attempts.Any(a => a.AttemptNumber == nextNumber && a.Status == AttemptStatus.Scheduled))
        {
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

    public bool IsWindowExpired(DateTimeOffset now) => IsOpen && now >= WindowEndsAt;

    private Result Transition(InsufficiencyStatusId to, DateTimeOffset now)
    {
        if (!InsufficiencyPlan.CanTransition(Status, to))
        {
            return Result.Fail(ErrorCodes.StatusNotAllowed,
                $"Insufficiency cannot move from '{Status}' to '{to}'.");
        }

        Status = to;
        SlaBand = to.ToString().ToLowerInvariant();
        ResolvedAt = InsufficiencyPlan.IsTerminal(to) ? now : ResolvedAt;

        return Result.Ok();
    }
}
