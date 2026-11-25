using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Insufficiency;
using Xunit;

namespace OptimaFY.Tests.Domain;

public sealed class InsufficiencyPlanTests
{
    [Fact]
    public void Plan_has_seven_attempts_in_the_documented_channel_order()
    {
        var channels = InsufficiencyPlan.Attempts.Select(a => a.Channel).ToArray();

        Assert.Equal(7, InsufficiencyPlan.Attempts.Count);
        Assert.Equal(
            [
                AttemptChannel.Email, AttemptChannel.Email,
                AttemptChannel.Call, AttemptChannel.Call, AttemptChannel.Call,
                AttemptChannel.Sms, AttemptChannel.Sms,
            ],
            channels);
    }

    [Fact]
    public void Plan_ends_fourteen_working_days_after_the_first_attempt()
    {
        var span = InsufficiencyPlan.Attempts.Sum(attempt => attempt.OffsetWorkingDays);

        Assert.Equal(14, span);
        Assert.True(span < InsufficiencyPlan.ResponseWindowWorkingDays,
            "the attempt plan must finish before the 21 working day window closes");
    }

    [Fact]
    public void Attempt_numbers_are_contiguous_and_one_based()
    {
        Assert.Equal(
            Enumerable.Range(1, 7),
            InsufficiencyPlan.Attempts.Select(attempt => attempt.AttemptNumber));
    }

    [Fact]
    public void For_rejects_numbers_outside_the_plan()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InsufficiencyPlan.For(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => InsufficiencyPlan.For(8));
    }

    [Theory]
    [InlineData(InsufficiencyStatusId.Resolved)]
    [InlineData(InsufficiencyStatusId.Returned)]
    [InlineData(InsufficiencyStatusId.FulfilmentUnsuccessful)]
    public void Terminal_statuses_accept_no_transition(InsufficiencyStatusId status)
    {
        Assert.True(InsufficiencyPlan.IsTerminal(status));
        Assert.False(InsufficiencyPlan.CanTransition(status, InsufficiencyStatusId.ResponseReceived));
    }

    [Fact]
    public void Response_may_be_followed_by_resolution_or_a_return()
    {
        Assert.True(InsufficiencyPlan.CanTransition(
            InsufficiencyStatusId.ResponseReceived, InsufficiencyStatusId.Resolved));
        Assert.True(InsufficiencyPlan.CanTransition(
            InsufficiencyStatusId.ResponseReceived, InsufficiencyStatusId.Returned));
        Assert.False(InsufficiencyPlan.CanTransition(
            InsufficiencyStatusId.ResponseReceived, InsufficiencyStatusId.FollowUp2Issued));
    }

    [Fact]
    public void Every_insufficiency_status_mirrors_onto_a_pending_case_status()
    {
        foreach (var status in Enum.GetValues<InsufficiencyStatusId>())
        {
            var mapped = CaseStatusCatalog.FromInsufficiencyStatus((byte)status);

            Assert.NotEqual(CaseStatusId.None, mapped);
            Assert.Equal(CaseStage.Pending, CaseStatusCatalog.StageOf(mapped));
        }
    }

    [Fact]
    public void Fulfilment_unsuccessful_mirrors_onto_the_eighth_case_status()
    {
        Assert.Equal(
            CaseStatusId.FulfilmentUnsuccessful,
            CaseStatusCatalog.FromInsufficiencyStatus((byte)InsufficiencyStatusId.FulfilmentUnsuccessful));
    }

    [Fact]
    public void Portal_status_hides_internal_stages()
    {
        Assert.Equal(PortalStatus.PendingActionRequired, CaseStatusCatalog.ToPortalStatus(CaseStage.Pending));
        Assert.Equal(PortalStatus.Closed, CaseStatusCatalog.ToPortalStatus(CaseStage.SentToCsg));
        Assert.Equal(PortalStatus.Closed, CaseStatusCatalog.ToPortalStatus(CaseStage.HandedToQa));
        Assert.Equal(PortalStatus.ApplicationInProgress, CaseStatusCatalog.ToPortalStatus(CaseStage.InProgress));
    }
}
