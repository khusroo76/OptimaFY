using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using Xunit;

namespace OptimaFY.Tests.Insufficiencies;

/// <summary>
/// The agreement is configuration, so the rules that keep it coherent live on the record itself:
/// ascending bands, a window long enough for the last band, and a customer key that always resolves
/// to the same profile row.
/// </summary>
public sealed class InsufficiencySlaPolicyTests
{
    [Fact]
    public void The_standard_agreement_matches_the_brd_baseline()
    {
        var policy = InsufficiencySlaPolicy.Standard;

        Assert.Equal(21, policy.ResponseWindowWorkingDays);
        Assert.Equal(SlaThresholds.Insufficiency, policy.Thresholds);
        Assert.True(policy.PauseWindowWhileReviewing);
        Assert.True(policy.IsDefault);
        Assert.Null(policy.Validate());
    }

    [Fact]
    public void A_customer_agreement_can_shorten_the_window_and_the_bands()
    {
        var policy = new InsufficiencySlaPolicy
        {
            CustomerId = "acme",
            Name = "acme-retail",
            ResponseWindowWorkingDays = 10,
            Thresholds = new SlaThresholds(3, 5, 7, 10),
            AttemptCount = 4,
            AttemptDelays = "1,2,2,2",
            FollowUpChannels = "email,call,call,sms",
        };

        Assert.Null(policy.Validate());
        Assert.False(policy.IsDefault);
        Assert.Equal(4800d, policy.WindowWorkingMinutes(480));
        Assert.Equal(SlaBand.Green, policy.Classify(3));
        Assert.Equal(SlaBand.Amber, policy.Classify(4));
        Assert.Equal(SlaBand.Red, policy.Classify(6));
        Assert.Equal(SlaBand.Purple, policy.Classify(9));
        Assert.Equal(SlaBand.Black, policy.Classify(10.5));
    }

    [Fact]
    public void The_plan_must_fit_inside_the_response_window()
    {
        // Seven attempts on the BRD rhythm span fifteen days: a ten day window would never reach attempts 5-7.
        var stranded = new InsufficiencySlaPolicy
        {
            CustomerId = "acme",
            Name = "acme-retail",
            ResponseWindowWorkingDays = 10,
            Thresholds = new SlaThresholds(3, 5, 7, 10),
        };

        var error = stranded.Validate();

        Assert.NotNull(error);
        Assert.Contains("follow-up plan", error);

        // Widening the window to hold the plan is the other way out.
        var widened = stranded with { ResponseWindowWorkingDays = 21, Thresholds = new SlaThresholds(9, 13, 17, 21) };

        Assert.Null(widened.Validate());
    }

    [Fact]
    public void The_attempt_count_is_data_and_the_offsets_follow_it()
    {
        var policy = new InsufficiencySlaPolicy
        {
            Name = "three-strikes",
            AttemptCount = 3,
            AttemptDelays = "2,4,6",
            FollowUpChannels = "email,call,sms",
        };

        Assert.Null(policy.Validate());
        Assert.Equal(3, policy.ResolvedFollowUpChannels.Count);
        Assert.Equal([2, 4, 6], policy.ResolvedAttemptDelays);

        // A plan whose length no longer matches the count is refused rather than half-executed.
        var mismatched = policy with { AttemptDelays = "2,4" };

        Assert.NotNull(mismatched.Validate());
    }

    [Fact]
    public void A_calendar_day_unit_is_measured_off_the_working_calendar()
    {
        var calendar = new InsufficiencySlaPolicy
        {
            Name = "three-clear-days",
            ResponseWindowWorkingDays = 3,
            Thresholds = new SlaThresholds(1, 2, 3, 3),
            Unit = TatUnit.CalendarDays,
            AttemptCount = 3,
            AttemptDelays = "1,1,1",
            FollowUpChannels = "email,call,sms",
        };

        Assert.Null(calendar.Validate());
        Assert.Equal(TatUnit.CalendarDays, calendar.Unit);
        Assert.True(calendar.Unit.IsDays());
        Assert.False(calendar.Unit.UsesWorkingCalendar());
    }

    [Theory]
    [InlineData(0, 0, 1, 2, 3)]
    [InlineData(61, 0, 1, 2, 3)]
    public void The_window_must_stay_inside_the_guard_rails(
        int window, double green, double amber, double red, double purple)
    {
        var policy = new InsufficiencySlaPolicy
        {
            Name = "edge",
            ResponseWindowWorkingDays = window,
            Thresholds = new SlaThresholds(green, amber, red, purple),
        };

        Assert.NotNull(policy.Validate());
    }

    [Fact]
    public void Bands_must_ascend_and_fit_inside_the_window()
    {
        var descending = new InsufficiencySlaPolicy
        {
            Name = "bad",
            ResponseWindowWorkingDays = 10,
            Thresholds = new SlaThresholds(9, 5, 7, 10),
        };

        Assert.NotNull(descending.Validate());

        var purpleBeyondWindow = new InsufficiencySlaPolicy
        {
            Name = "bad",
            ResponseWindowWorkingDays = 10,
            Thresholds = new SlaThresholds(3, 5, 7, 11),
        };

        Assert.NotNull(purpleBeyondWindow.Validate());

        var noName = new InsufficiencySlaPolicy { Name = "  " };

        Assert.NotNull(noName.Validate());
    }

    [Theory]
    [InlineData("  ACME  ", "acme")]
    [InlineData("acme-retail", "acme-retail")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void Customer_keys_are_normalized_before_they_are_matched(string? input, string expected)
    {
        Assert.Equal(expected, InsufficiencySlaPolicy.NormalizeCustomerId(input));
    }
}
