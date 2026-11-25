using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.StateMachine;
using Xunit;

namespace OptimaFY.Tests.StateMachine;

public sealed class CaseAggregationTests
{
    [Fact]
    public void Aggregation_waits_until_every_check_is_terminal()
    {
        var outcome = CaseAggregation.Aggregate(
            [CheckResult.Positive, CheckResult.Negative, CheckResult.None]);

        Assert.Equal(CaseReportOutcome.Pending, outcome);
    }

    [Fact]
    public void Any_negative_wins_over_utv_and_positive()
    {
        var outcome = CaseAggregation.Aggregate(
            [CheckResult.Positive, CheckResult.Utv, CheckResult.Negative]);

        Assert.Equal(CaseReportOutcome.Negative, outcome);
    }

    [Fact]
    public void Utv_wins_when_no_check_is_negative()
    {
        var outcome = CaseAggregation.Aggregate(
            [CheckResult.Positive, CheckResult.Utv, CheckResult.Positive]);

        Assert.Equal(CaseReportOutcome.Utv, outcome);
    }

    [Fact]
    public void Three_positives_compose_a_positive_report()
    {
        var outcome = CaseAggregation.Aggregate(
            [CheckResult.Positive, CheckResult.Positive, CheckResult.Positive]);

        Assert.Equal(CaseReportOutcome.Positive, outcome);
        Assert.True(CaseAggregation.AllTerminal(
            [CheckResult.Positive, CheckResult.Positive, CheckResult.Positive]));
    }

    [Fact]
    public void Empty_check_set_is_pending_not_positive()
    {
        Assert.Equal(CaseReportOutcome.Pending, CaseAggregation.Aggregate(Array.Empty<CheckResult>()));
        Assert.True(CaseAggregation.AllTerminal(Array.Empty<CheckResult>()));
    }

    [Fact]
    public void Outlook_works_on_the_spoke_projection()
    {
        (SpokeType Type, CheckResult Result)[] spokes =
        [
            (SpokeType.Education, CheckResult.Positive),
            (SpokeType.Employment, CheckResult.Utv),
            (SpokeType.Certification, CheckResult.None),
        ];

        Assert.False(CaseAggregation.IsComplete(spokes));
        Assert.Equal(CaseReportOutcome.Pending, CaseAggregation.Aggregate(spokes));

        spokes[2] = (SpokeType.Certification, CheckResult.Positive);

        Assert.True(CaseAggregation.IsComplete(spokes));
        Assert.Equal(CaseReportOutcome.Utv, CaseAggregation.Aggregate(spokes));
    }
}
