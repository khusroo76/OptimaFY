using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using Xunit;

namespace OptimaFY.Tests.Time;

/// <summary>
/// The working week is contract data: a customer may run Sunday-Thursday, Monday-Friday or six days. Parsing
/// has to survive what an operator types, and the canonical form has to be stable so two agreements that name
/// the same week are byte-identical.
/// </summary>
public sealed class WorkingWeekTests
{
    [Fact]
    public void The_canonical_form_is_sunday_to_saturday_order()
    {
        var week = WorkingWeek.Parse("thursday, sunday, monday, tuesday, wednesday");

        Assert.Equal("sunday,monday,tuesday,wednesday,thursday", week.ToCsv());
        Assert.Equal(5, week.Count);
        Assert.True(week.IsWorking(DayOfWeek.Thursday));
        Assert.False(week.IsWorking(DayOfWeek.Friday));
    }

    [Fact]
    public void A_range_is_expanded_and_three_letter_names_are_accepted()
    {
        Assert.Equal(WorkingWeek.SundayToThursday.ToCsv(), WorkingWeek.Parse("sun-thu").ToCsv());
        Assert.Equal(WorkingWeek.MondayToFriday.ToCsv(), WorkingWeek.Parse("mon-fri").ToCsv());
        Assert.Equal(7, WorkingWeek.Parse("all").Count);
        Assert.Equal(7, WorkingWeek.Parse("every day").Count);
    }

    [Fact]
    public void An_unusable_value_falls_back_instead_of_throwing()
    {
        Assert.Equal(WorkingWeek.MondayToFriday.ToCsv(), WorkingWeek.Parse("", WorkingWeek.MondayToFriday).ToCsv());
        Assert.Equal(WorkingWeek.MondayToFriday.ToCsv(), WorkingWeek.Parse("t", WorkingWeek.MondayToFriday).ToCsv());
        Assert.Equal(WorkingWeek.MondayToFriday.ToCsv(), WorkingWeek.Parse("nonsense", WorkingWeek.MondayToFriday).ToCsv());
        Assert.Null(WorkingWeek.Validate(null));
        Assert.NotNull(WorkingWeek.Validate("..."));
    }

    [Fact]
    public void A_working_week_can_be_applied_to_the_service_calendar()
    {
        IWorkingDayCalendar service = new WorkingDayCalendar(new WorkingDayOptions
        {
            TimeZoneId = "UTC",
            WorkingDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"],
            StartTime = "08:00",
            EndTime = "16:00",
            Holidays = [],
        });

        var sundayToThursday = service.WithWeek(WorkingWeek.SundayToThursday);

        Assert.True(sundayToThursday.IsWorkingDay(new DateOnly(2026, 3, 1)));  // Sunday
        Assert.False(sundayToThursday.IsWorkingDay(new DateOnly(2026, 2, 27))); // Friday
        Assert.False(sundayToThursday.IsWorkingDay(new DateOnly(2026, 2, 28))); // Saturday

        // The window and the time zone travel with the week.
        Assert.Equal(service.WorkingMinutesPerDay, sundayToThursday.WorkingMinutesPerDay);
        Assert.Equal(service.TimeZone, sundayToThursday.TimeZone);
    }
}
