using OptimaFY.CaseSlaEngine.Domain;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using Xunit;

namespace OptimaFY.Tests.Sla;

/// <summary>
/// The case clock is a stopwatch: pausing folds the elapsed run into the total and resuming starts a new
/// segment, so a case that waited for the applicant keeps exactly the remainder it had. These tests pin the
/// behaviour the old wiring got wrong - sufficiency used to close the clock for good, and a later round found a
/// dead row - and the unit/week choice the key account manager now owns.
/// </summary>
public sealed class SlaTimerTests
{
    private static readonly DateTimeOffset Monday = new(2026, 3, 2, 8, 0, 0, TimeSpan.Zero);

    private static IWorkingDayCalendar Calendar() => new WorkingDayCalendar(new WorkingDayOptions
    {
        TimeZoneId = "UTC",
        WorkingDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"],
        StartTime = "08:00",
        EndTime = "16:00",
        Holidays = [],
    });

    private static TatAgreement Agreement(
        TatUnit unit = TatUnit.WorkingHours,
        double target = 12,
        SlaThresholds? thresholds = null,
        WorkingWeek? week = null) =>
        TatAgreement.Default(week) with
        {
            CaseClock = TatAgreement.Default(week).CaseClock with
            {
                Unit = unit,
                Target = target,
                Thresholds = thresholds ?? SlaThresholds.Validation,
            },
        };

    [Fact]
    public void Pausing_and_resuming_keeps_the_remainder()
    {
        var calendar = Calendar();
        var timer = SlaTimer.Start(Guid.NewGuid(), "FY-260302-00001", SlaKind.Validation, Monday, Agreement(), "ACME");

        Assert.True(timer.Pause(Monday.AddHours(2), calendar));
        Assert.Equal(SlaClockState.Paused, timer.State);
        Assert.Equal(2, timer.Elapsed(Monday.AddHours(2), calendar), 3);

        // Two days with the clock stopped cost the case nothing.
        Assert.Equal(2, timer.Elapsed(Monday.AddDays(2), calendar), 3);
        Assert.Equal(10, timer.Remaining(Monday.AddDays(2), calendar), 3);

        Assert.True(timer.Resume(Monday.AddDays(2)));
        Assert.Equal(SlaClockState.Running, timer.State);

        // ...and it carries on from 2 h, not from zero.
        Assert.Equal(2.5, timer.Elapsed(Monday.AddDays(2).AddMinutes(30), calendar), 3);
        Assert.Equal(9.5, timer.Remaining(Monday.AddDays(2).AddMinutes(30), calendar), 3);
    }

    [Fact]
    public void A_closed_clock_reopens_with_what_it_had_left()
    {
        var calendar = Calendar();
        var timer = SlaTimer.Start(Guid.NewGuid(), "FY-260302-00002", SlaKind.Validation, Monday, Agreement());

        timer.Pause(Monday.AddHours(3), calendar);
        Assert.True(timer.Close(Monday.AddHours(3), calendar));
        Assert.Equal(SlaClockState.Closed, timer.State);

        // A second insufficiency round must not find a dead row: it resumes with 9 h left.
        Assert.True(timer.Reopen(Monday.AddDays(5)));
        Assert.Equal(SlaClockState.Running, timer.State);
        Assert.Null(timer.ClosedAt);
        Assert.Equal(3, timer.Elapsed(Monday.AddDays(5), calendar), 3);
        Assert.Equal(9, timer.Remaining(Monday.AddDays(5), calendar), 3);
    }

    [Fact]
    public void The_pause_rule_is_stage_driven()
    {
        var rule = TatAgreement.Default().CaseClock;

        Assert.True(rule.PausesOn(CaseStage.Pending));
        Assert.False(rule.PausesOn(CaseStage.UnderReview));
        Assert.False(rule.PausesOn(CaseStage.Sufficient));

        // The insufficiency clock pauses on the stage where the applicant cannot act, and nowhere else.
        var insufficiency = TatAgreement.Default().InsufficiencyClock;

        Assert.True(insufficiency.PausesOn(CaseStage.UnderReview));
        Assert.False(insufficiency.PausesOn(CaseStage.Pending));

        // A customer may negotiate a different pair of stages without a code change.
        var custom = rule with { PauseStages = [CaseStage.Pending, CaseStage.UnderReview] };

        Assert.True(custom.PausesOn(CaseStage.UnderReview));
        Assert.Equal("pending,underreview", custom.PauseStagesCsv);
        Assert.Equal(2, TatClockRule.ParseStages(custom.PauseStagesCsv).Count);
    }

    [Fact]
    public void A_calendar_day_target_ignores_the_working_week()
    {
        var calendar = Calendar();

        var working = SlaTimer.Start(
            Guid.NewGuid(), "FY-1", SlaKind.Validation, Monday,
            Agreement(TatUnit.WorkingDays, 3, new SlaThresholds(1, 2, 3, 3), WorkingWeek.MondayToFriday));

        var calendarDays = SlaTimer.Start(
            Guid.NewGuid(), "FY-2", SlaKind.Validation, Monday,
            Agreement(TatUnit.CalendarDays, 3, new SlaThresholds(1, 2, 3, 3), WorkingWeek.MondayToFriday));

        // Monday 08:00 + 3 working days = Thursday 08:00; three calendar days is Thursday 08:00 too.
        Assert.Equal(3, working.Elapsed(Monday.AddDays(3), calendar), 3);
        Assert.Equal(3, calendarDays.Elapsed(Monday.AddDays(3), calendar), 3);

        // Over the weekend the two disagree, which is the whole point of letting the customer choose: six
        // calendar days after Monday 08:00 is Sunday, but the working clock stopped at Friday 16:00.
        Assert.Equal(5, working.Elapsed(Monday.AddDays(6), calendar), 3);
        Assert.Equal(6, calendarDays.Elapsed(Monday.AddDays(6), calendar), 3);

        Assert.Equal(TatUnit.CalendarDays, calendarDays.Unit);
        Assert.False(calendarDays.Unit.UsesWorkingCalendar());
    }

    [Fact]
    public void The_customer_week_is_applied_to_the_clock()
    {
        var calendar = Calendar();

        // Thursday 15:00 in a Monday-Friday service, measured on a Sunday-Thursday week.
        var thursday = new DateTimeOffset(2026, 3, 5, 15, 0, 0, TimeSpan.Zero);

        var timer = SlaTimer.Start(
            Guid.NewGuid(), "FY-3", SlaKind.Validation, thursday,
            Agreement(TatUnit.WorkingHours, 12, week: WorkingWeek.SundayToThursday));

        // Friday and Saturday are the customer's weekend, so no time passes across them.
        Assert.Equal(1, timer.Elapsed(thursday.AddDays(1), calendar), 3);
        Assert.Equal(1, timer.Elapsed(thursday.AddDays(2), calendar), 3);

        // Sunday 08:30 is inside the next working window: the count picks up again there.
        var sunday = new DateTimeOffset(2026, 3, 8, 8, 30, 0, TimeSpan.Zero);

        Assert.Equal(1.5, timer.Elapsed(sunday, calendar), 3);
    }

    [Fact]
    public void Bands_come_from_the_clock_snapshot_not_from_a_constant()
    {
        var calendar = Calendar();

        var timer = SlaTimer.Start(
            Guid.NewGuid(), "FY-4", SlaKind.Validation, Monday,
            Agreement(TatUnit.WorkingHours, 4, new SlaThresholds(2, 4, 6, 8)));

        Assert.Equal(SlaBand.Green, timer.Evaluate(Monday.AddHours(1), calendar).Current);
        Assert.Equal(SlaBand.Amber, timer.Evaluate(Monday.AddHours(3), calendar).Current);
        Assert.Equal(SlaBand.Red, timer.Evaluate(Monday.AddHours(5), calendar).Current);

        // Tuesday 09:00 is 9 working hours in: past the customer's own purple bound of 8.
        var breached = timer.Evaluate(Monday.AddDays(1).AddHours(1), calendar);

        Assert.Equal(SlaBand.Black, breached.Current);
        Assert.True(breached.Breached);
        Assert.Equal(SlaClockState.Expired, timer.State);
    }
}
