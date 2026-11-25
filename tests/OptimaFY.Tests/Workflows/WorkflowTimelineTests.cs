using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Workflows;

public sealed class WorkflowTimelineTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(5, 7)]
    [InlineData(10, 14)]
    [InlineData(14, 18)]
    [InlineData(21, 29)]
    public void Working_days_are_padded_to_conservative_calendar_days(int workingDays, int calendarDays)
    {
        Assert.Equal(calendarDays, WorkflowTimeline.CalendarDaysFor(workingDays));
    }

    [Fact]
    public void The_first_gap_matches_the_plan_offset()
    {
        var nextAttempt = InsufficiencyPlan.For(2);

        Assert.Equal(
            TimeSpan.FromDays(nextAttempt.OffsetWorkingDays),
            WorkflowTimeline.DelayAfterAttempt(1));
    }

    [Fact]
    public void The_last_attempt_has_no_following_delay()
    {
        Assert.Equal(TimeSpan.Zero, WorkflowTimeline.DelayAfterAttempt(InsufficiencyPlan.MaxAttempts));
        Assert.Equal(TimeSpan.Zero, WorkflowTimeline.DelayAfterAttempt(0));
    }

    [Fact]
    public void The_whole_plan_stays_inside_the_twenty_one_working_day_window()
    {
        var total = Enumerable.Range(1, InsufficiencyPlan.MaxAttempts)
            .Sum(attempt => WorkflowTimeline.DelayAfterAttempt(attempt).TotalDays);

        var window = WorkflowTimeline.CalendarDaysFor(InsufficiencyPlan.ResponseWindowWorkingDays);

        Assert.True(total < window, $"Attempts span {total} calendar days, window is {window}.");
    }
}
