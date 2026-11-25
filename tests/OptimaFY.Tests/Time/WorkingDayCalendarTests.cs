using System.Globalization;
using OptimaFY.Core.Time;
using Xunit;

namespace OptimaFY.Tests.Time;

public sealed class WorkingDayCalendarTests
{
    private static readonly WorkingDayCalendar Calendar = new(new WorkingDayOptions());

    private static DateTimeOffset At(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-01-01", true)]  // Thursday
    [InlineData("2026-01-02", false)] // Friday - weekend
    [InlineData("2026-01-03", false)] // Saturday - weekend
    [InlineData("2026-01-04", true)]  // Sunday - first working day
    public void IsWorkingDay_follows_the_saudi_working_week(string date, bool expected)
    {
        var day = DateOnly.Parse(date, CultureInfo.InvariantCulture);

        Assert.Equal(expected, Calendar.IsWorkingDay(day));
    }

    [Fact]
    public void NextWorkingMoment_moves_friday_noon_to_sunday_0800()
    {
        var fridayNoon = At("2026-01-02T12:00:00+03:00");

        Assert.Equal(At("2026-01-04T08:00:00+03:00"), Calendar.NextWorkingMoment(fridayNoon));
    }

    [Fact]
    public void NextWorkingMoment_is_idempotent_inside_the_window()
    {
        var mondayMorning = At("2026-01-05T10:30:00+03:00");

        Assert.Equal(mondayMorning, Calendar.NextWorkingMoment(mondayMorning));
    }

    [Fact]
    public void AddWorkingMinutes_rolls_over_the_weekend()
    {
        // Thursday 15:00 + 120 working minutes = 1h on Thursday, 1h on Sunday from 08:00.
        var thursdayLate = At("2026-01-01T15:00:00+03:00");

        Assert.Equal(At("2026-01-04T09:00:00+03:00"), Calendar.AddWorkingMinutes(thursdayLate, 120));
    }

    [Fact]
    public void WorkingMinutesBetween_ignores_the_weekend()
    {
        var thursdayLate = At("2026-01-01T15:00:00+03:00");
        var sundayMorning = At("2026-01-04T09:00:00+03:00");

        Assert.Equal(120d, Calendar.WorkingMinutesBetween(thursdayLate, sundayMorning), 1);
    }

    [Fact]
    public void WorkingMinutesBetween_is_zero_across_a_holiday()
    {
        var calendar = new WorkingDayCalendar(new WorkingDayOptions { Holidays = ["2026-01-05"] });

        var sundayEvening = At("2026-01-04T16:00:00+03:00");
        var mondayEvening = At("2026-01-05T16:00:00+03:00");

        Assert.Equal(0d, calendar.WorkingMinutesBetween(sundayEvening, mondayEvening), 1);
    }

    [Fact]
    public void AddWorkingDays_keeps_the_time_of_day()
    {
        var sunday = At("2026-01-04T09:00:00+03:00");

        Assert.Equal(At("2026-01-08T09:00:00+03:00"), Calendar.AddWorkingDays(sunday, 4));
    }

    [Fact]
    public void Response_window_of_21_working_days_ends_on_2_february()
    {
        var raised = At("2026-01-04T09:00:00+03:00");

        Assert.Equal(At("2026-02-02T09:00:00+03:00"), Calendar.AddWorkingDays(raised, 21));
    }

    [Fact]
    public void WorkingDaysBetween_reports_fractional_days()
    {
        var monday8 = At("2026-01-05T08:00:00+03:00");
        var monday12 = At("2026-01-05T12:00:00+03:00");

        Assert.Equal(0.5d, Calendar.WorkingDaysBetween(monday8, monday12), 2);
    }
}
