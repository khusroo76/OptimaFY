using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;
using Xunit;

namespace OptimaFY.Tests.Insufficiencies;

/// <summary>
/// The clock is the contract with the applicant: it counts working time only, it stops while the
/// corrections are reviewed, and the numbers always come from the calendar — never from a wall-clock
/// subtraction. Every test drives a real <see cref="WorkingDayCalendar"/>.
/// </summary>
public sealed class InsufficiencyClockTests
{
    /// <summary>Monday 2 March 2026, 09:00 UTC — the working day started an hour ago.</summary>
    private static readonly DateTimeOffset Monday = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static readonly IWorkingDayCalendar Calendar = new WorkingDayCalendar(new WorkingDayOptions
    {
        TimeZoneId = "UTC",
        WorkingDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"],
        StartTime = "08:00",
        EndTime = "16:00",
        Holidays = [],
    });

    private static InsufficiencySlaPolicy Policy(
        int window = 10,
        double green = 3,
        double amber = 5,
        double red = 7,
        bool pause = true) =>
        new()
        {
            CustomerId = "acme",
            Name = "acme-sla",
            ResponseWindowWorkingDays = window,
            Thresholds = new SlaThresholds(green, amber, red, window),
            PauseWindowWhileReviewing = pause,
        };

    private static Insufficiency Raise(
        InsufficiencySlaPolicy? policy = null,
        DateTimeOffset? at = null)
    {
        var now = at ?? Monday;

        var insufficiency = Insufficiency.Raise(
            Guid.NewGuid(), "FY-260302-00001", InsufficiencyType.MissingDocuments,
            "Bank statement missing", "ACME", policy ?? Policy(), now, Calendar);

        Assert.True(insufficiency.RaiseToApplicant(now, Calendar).IsSuccess);

        return insufficiency;
    }

    private static DateTimeOffset AfterWorkingDays(DateTimeOffset start, double days) =>
        Calendar.AddWorkingMinutes(start, days * Calendar.WorkingMinutesPerDay);

    [Fact]
    public void The_window_opens_at_the_first_working_moment_and_ends_after_the_customer_days()
    {
        var insufficiency = Raise();

        Assert.Equal("acme", insufficiency.CustomerId);
        Assert.Equal("acme-sla", insufficiency.SlaProfileName);
        Assert.Equal(Monday, insufficiency.WindowStartedAt);
        Assert.Equal(Calendar.AddWorkingDays(Monday, 10), insufficiency.WindowEndsAt);
        Assert.Equal(10, insufficiency.ResponseWindowWorkingDays);

        var clock = insufficiency.ReadClock(Monday, Calendar);

        Assert.Equal(SlaClockState.Running, clock.State);
        Assert.Equal(SlaBand.Green, clock.Band);
        Assert.Equal(0, clock.ElapsedWorkingDays);
        Assert.Equal(10, clock.RemainingWorkingDays);
        Assert.Equal(80, clock.RemainingWorkingHours);
        Assert.False(clock.Expired);
    }
    [Fact]
    public void Remaining_time_is_reported_in_working_days_hours_and_minutes()
    {
        var insufficiency = Raise();
        var now = AfterWorkingDays(Monday, 4);

        var clock = insufficiency.ReadClock(now, Calendar);

        Assert.Equal(4, clock.ElapsedWorkingDays);
        Assert.Equal(6, clock.RemainingWorkingDays);
        Assert.Equal(48, clock.RemainingWorkingHours);
        Assert.Equal(2880, clock.RemainingWorkingMinutes);
        Assert.Equal(40, clock.PercentUsed);
        Assert.Equal(SlaBand.Amber, clock.Band);
    }

    [Fact]
    public void The_weekend_does_not_consume_the_applicants_time()
    {
        var insufficiency = Raise(new InsufficiencySlaPolicy
        {
            CustomerId = "acme",
            Name = "acme-sla",
            ResponseWindowWorkingDays = 21,
            Thresholds = SlaThresholds.Insufficiency,
        });

        var fridayClose = new DateTimeOffset(2026, 3, 6, 16, 0, 0, TimeSpan.Zero);
        var saturdayNoon = new DateTimeOffset(2026, 3, 7, 12, 0, 0, TimeSpan.Zero);

        var atClose = insufficiency.ReadClock(fridayClose, Calendar);
        var atWeekend = insufficiency.ReadClock(saturdayNoon, Calendar);

        // 09:00 Monday to 16:00 Friday is four full days plus the first morning: 4.875 working days.
        Assert.Equal(4.875, atClose.ElapsedWorkingDays);
        Assert.Equal(atClose.ElapsedWorkingDays, atWeekend.ElapsedWorkingDays);
        Assert.Equal(16.125, atWeekend.RemainingWorkingDays);
    }

    [Fact]
    public void Bands_follow_the_customer_thresholds_and_black_means_overdue()
    {
        var insufficiency = Raise(Policy(window: 10, green: 3, amber: 5, red: 7));

        Assert.Equal(SlaBand.Green, insufficiency.ReadClock(AfterWorkingDays(Monday, 3), Calendar).Band);
        Assert.Equal(SlaBand.Amber, insufficiency.ReadClock(AfterWorkingDays(Monday, 5), Calendar).Band);
        Assert.Equal(SlaBand.Red, insufficiency.ReadClock(AfterWorkingDays(Monday, 7), Calendar).Band);
        Assert.Equal(SlaBand.Purple, insufficiency.ReadClock(AfterWorkingDays(Monday, 10), Calendar).Band);
        Assert.Equal(SlaBand.Black, insufficiency.ReadClock(AfterWorkingDays(Monday, 11), Calendar).Band);
    }

    [Fact]
    public void Corrections_under_review_pause_the_clock_and_a_rejection_resumes_it()
    {
        var insufficiency = Raise();

        var pausedAt = new DateTimeOffset(2026, 3, 3, 10, 0, 0, TimeSpan.Zero);

        Assert.True(insufficiency.RecordResponse(pausedAt, Calendar).IsSuccess);
        Assert.Equal(SlaClockState.Paused, insufficiency.ClockState);

        var consumedAtPause = insufficiency.ReadClock(pausedAt, Calendar);
        var stillPaused = insufficiency.ReadClock(AfterWorkingDays(pausedAt, 3), Calendar);

        // 09:00 Monday to 10:00 Tuesday = 7 + 2 working hours.
        Assert.Equal(1.125, consumedAtPause.ElapsedWorkingDays);
        Assert.Equal(consumedAtPause.ElapsedWorkingDays, stillPaused.ElapsedWorkingDays);

        var raisedAgain = AfterWorkingDays(pausedAt, 3);

        Assert.True(insufficiency.RaiseToApplicant(raisedAgain, Calendar).IsSuccess);
        Assert.Equal(SlaClockState.Running, insufficiency.ClockState);

        var resumed = insufficiency.ReadClock(Calendar.AddWorkingHours(raisedAgain, 4), Calendar);

        Assert.Equal(consumedAtPause.ElapsedWorkingDays + 0.5, resumed.ElapsedWorkingDays);
    }

    [Fact]
    public void A_customer_that_keeps_the_clock_running_during_review_is_honoured()
    {
        var insufficiency = Raise(Policy(pause: false));
        var at = AfterWorkingDays(Monday, 2);

        Assert.True(insufficiency.RecordResponse(at, Calendar).IsSuccess);
        Assert.Equal(SlaClockState.Running, insufficiency.ClockState);
        Assert.Equal(4, insufficiency.ReadClock(AfterWorkingDays(Monday, 4), Calendar).ElapsedWorkingDays);
    }
    [Fact]
    public void The_sweep_evaluation_flags_the_breach_and_stops_the_clock()
    {
        var insufficiency = Raise(Policy(window: 5, green: 1, amber: 2, red: 3));

        var beforeDeadline = insufficiency.Evaluate(AfterWorkingDays(Monday, 4), Calendar);

        Assert.False(beforeDeadline.Expired);
        Assert.Equal(SlaClockState.Running, beforeDeadline.State);

        var atDeadline = insufficiency.Evaluate(AfterWorkingDays(Monday, 5), Calendar);

        Assert.True(atDeadline.Expired);
        Assert.Equal(SlaClockState.Expired, atDeadline.State);
        Assert.Equal(SlaBand.Purple, atDeadline.Clock.Band);

        var afterDeadline = insufficiency.Evaluate(AfterWorkingDays(Monday, 6), Calendar);

        Assert.Equal(SlaBand.Black, afterDeadline.Clock.Band);
        Assert.True(afterDeadline.Expired);
    }

    [Fact]
    public void Closing_the_insufficiency_freezes_the_consumed_time()
    {
        var insufficiency = Raise();
        var at = AfterWorkingDays(Monday, 2);

        Assert.True(insufficiency.RecordResponse(at, Calendar).IsSuccess);
        Assert.True(insufficiency.Resolve(at, Calendar).IsSuccess);

        Assert.Equal(SlaClockState.Closed, insufficiency.ClockState);

        var later = insufficiency.ReadClock(AfterWorkingDays(at, 5), Calendar);

        Assert.Equal(2, later.ElapsedWorkingDays);
        Assert.Equal(SlaClockState.Closed, later.State);
    }

    [Fact]
    public void Recording_an_attempt_schedules_the_next_one_and_ends_the_plan_after_seven()
    {
        var insufficiency = Raise();

        // BRD §6.3: attempt 1 is due the next working day, not at the moment the window opens.
        Assert.Equal(1, insufficiency.NextAttemptNumber);
        Assert.Equal(Calendar.AddWorkingDays(insufficiency.WindowStartedAt, 1), insufficiency.NextAttemptDueAt);
        Assert.Equal(AttemptChannel.Email, insufficiency.NextAttemptPlan!.Channel);

        var first = insufficiency.RecordAttempt(
            1, AttemptOutcome.EmailBounced, "agent.one", null, Monday, Calendar);

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal(2, insufficiency.NextAttemptNumber);

        // The plan is relative: three working days after the contact that was actually made.
        Assert.Equal(Calendar.AddWorkingDays(Monday, 3), insufficiency.NextAttemptDueAt);

        for (var attempt = 2; attempt <= InsufficiencyPlan.MaxAttempts; attempt++)
        {
            var outcome = InsufficiencyPlan.For(attempt).Channel == AttemptChannel.Call
                ? AttemptOutcome.NoAnswer
                : AttemptOutcome.DeliveryFailed;

            var recorded = insufficiency.RecordAttempt(
                attempt, outcome, "agent.one", null, AfterWorkingDays(Monday, attempt), Calendar);

            Assert.True(recorded.IsSuccess, recorded.Error?.Message);
        }

        Assert.Null(insufficiency.NextAttemptDueAt);
        Assert.Null(insufficiency.NextAttemptNumber);
        Assert.Equal(0, insufficiency.AttemptsRemaining);
    }

    [Fact]
    public void An_attempt_can_only_be_claimed_as_due_once()
    {
        var insufficiency = Raise();

        // Nothing is due before the first attempt's date.
        Assert.False(insufficiency.TryClaimAttemptNotice(Monday));

        var firstDue = insufficiency.NextAttemptDueAt!.Value;

        Assert.True(insufficiency.TryClaimAttemptNotice(firstDue));
        Assert.False(insufficiency.TryClaimAttemptNotice(firstDue));

        insufficiency.RecordAttempt(1, AttemptOutcome.EmailBounced, "agent.one", null, firstDue, Calendar);

        var dueAt = insufficiency.NextAttemptDueAt!.Value;

        Assert.False(insufficiency.TryClaimAttemptNotice(dueAt.AddDays(-1)));
        Assert.True(insufficiency.TryClaimAttemptNotice(dueAt));
        Assert.False(insufficiency.TryClaimAttemptNotice(dueAt));
    }

    [Fact]
    public void A_call_needs_call_details_and_a_message_attempt_cannot_be_answered()
    {
        var insufficiency = Raise();

        var answeredByEmail = insufficiency.RecordAttempt(
            1, AttemptOutcome.Answered, "agent.one", null, Monday, Calendar);

        Assert.True(answeredByEmail.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, answeredByEmail.Error?.Code);

        // Attempt 3 is the first call in the house plan.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var outcome = InsufficiencyPlan.For(attempt).Channel == AttemptChannel.Call
                ? AttemptOutcome.NoAnswer
                : AttemptOutcome.Sent;

            Assert.True(insufficiency
                .RecordAttempt(attempt, outcome, "agent.one", null, AfterWorkingDays(Monday, attempt), Calendar)
                .IsSuccess);
        }

        var missingNumber = insufficiency.RecordCall(
            3, AttemptOutcome.Answered, "agent.one", " ", 42, null, AfterWorkingDays(Monday, 3), Calendar);

        Assert.True(missingNumber.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, missingNumber.Error?.Code);

        var call = insufficiency.RecordCall(
            3, AttemptOutcome.PromisedToSubmit, "agent.one", "+966500000000", 42, "will upload today",
            AfterWorkingDays(Monday, 3), Calendar);

        Assert.True(call.IsSuccess, call.Error?.Message);
        Assert.Equal(AttemptChannel.Call, call.Value.Channel);
        Assert.Equal(42, call.Value.CallDurationSeconds);
        Assert.Equal("+966500000000", call.Value.CalledNumber);
    }

    [Fact]
    public void Corrections_suspend_the_remaining_attempts_and_a_rejection_re_arms_them()
    {
        var insufficiency = Raise();

        var beforeDue = insufficiency.NextAttemptDueAt;

        Assert.True(insufficiency.RecordResponse(AfterWorkingDays(Monday, 1), Calendar).IsSuccess);

        // BRD §6.4: suspended, never deleted.
        Assert.Null(insufficiency.NextAttemptDueAt);
        Assert.All(
            insufficiency.Attempts.Where(attempt => attempt.Status == AttemptStatus.Performed).ToArray(),
            attempt => Assert.Equal(AttemptStatus.Performed, attempt.Status));
        Assert.Contains(insufficiency.Attempts, attempt => attempt.Status == AttemptStatus.Suspended);

        Assert.True(insufficiency.RaiseToApplicant(AfterWorkingDays(Monday, 2), Calendar).IsSuccess);

        Assert.NotNull(insufficiency.NextAttemptDueAt);
        Assert.Equal(beforeDue, insufficiency.NextAttemptDueAt);
        Assert.DoesNotContain(insufficiency.Attempts, attempt => attempt.Status == AttemptStatus.Suspended);
    }
}
