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
                AttemptChannel.Sms, AttemptChannel.WhatsApp,
            ],
            channels);
    }

    [Fact]
    public void Plan_finishes_inside_the_twenty_one_working_day_window()
    {
        // The delays are relative (BRD §6.3: "3 working days after attempt N"), so the plan length is the sum.
        var span = InsufficiencyPlan.Attempts.Sum(attempt => attempt.DelayWorkingDays);

        Assert.Equal(15, span);
        Assert.True(span < InsufficiencyPlan.ResponseWindowWorkingDays,
            "the attempt plan must finish before the 21 working day window closes");
    }

    [Fact]
    public void The_first_attempt_is_the_next_working_day()
    {
        Assert.Equal(1, InsufficiencyPlan.For(1).DelayWorkingDays);
        Assert.Equal(AttemptChannel.Email, InsufficiencyPlan.For(1).Channel);
    }

    [Fact]
    public void A_customer_plan_can_swap_sms_for_whatsapp_without_changing_the_timing()
    {
        var channels = InsufficiencyPlan.Parse("email,email,call,call,call,sms,sms");

        Assert.Equal(AttemptChannel.Sms, InsufficiencyPlan.For(7, channels).Channel);
        Assert.Equal(1, InsufficiencyPlan.For(7, channels).DelayWorkingDays);

        // A malformed plan degrades to the house mix instead of stopping the follow-ups.
        Assert.Equal(InsufficiencyPlan.DefaultChannels, InsufficiencyPlan.Parse("email,sms"));

        Assert.False(InsufficiencyPlan.IsValidChannelPlan("email,sms"));
        Assert.True(InsufficiencyPlan.IsValidChannelPlan("email,email,call,call,call,sms,whatsapp"));
        Assert.True(InsufficiencyPlan.IsValidChannelPlan(null));
        Assert.Equal("email,email,call,call,call,sms,whatsapp", InsufficiencyPlan.DefaultChannelPlan);
    }

    [Fact]
    public void A_plan_needs_seven_attempts_and_at_least_one_message_channel()
    {
        Assert.NotNull(InsufficiencyPlan.Validate([AttemptChannel.Call, AttemptChannel.Call]));
        Assert.NotNull(InsufficiencyPlan.Validate(
            [AttemptChannel.Call, AttemptChannel.Call, AttemptChannel.Call,
             AttemptChannel.Call, AttemptChannel.Call, AttemptChannel.Call, AttemptChannel.Call]));
        Assert.Null(InsufficiencyPlan.Validate(InsufficiencyPlan.DefaultChannels));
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
    [InlineData(InsufficiencyStatusId.HandedToQa)]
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
        Assert.Equal(PortalStatus.Closed, CaseStatusCatalog.ToPortalStatus(CaseStage.Finalised));
        Assert.Equal(PortalStatus.Closed, CaseStatusCatalog.ToPortalStatus(CaseStage.HandedToQa));
        Assert.Equal(PortalStatus.ApplicationInProgress, CaseStatusCatalog.ToPortalStatus(CaseStage.InProgress));
    }
}
