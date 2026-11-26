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
