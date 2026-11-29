using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.StateMachine;
using Xunit;

namespace OptimaFY.Tests.StateMachine;

public sealed class CaseStateMachineTests
{
    private const string Owner = "agent-0001";

    [Fact]
    public void Activate_moves_a_submitted_case_to_in_progress()
    {
        var result = CaseStateMachine.Validate(
            CaseStage.Submitted, CaseTransitionTrigger.Activate, CaseActor.System, null, Owner);

        Assert.True(result.IsSuccess);
        Assert.Equal(CaseStage.InProgress, result.Value.To);
    }

    [Fact]
    public void Activate_without_an_owner_is_rejected()
    {
        var result = CaseStateMachine.Validate(
            CaseStage.Submitted, CaseTransitionTrigger.Activate, CaseActor.System, null, ownerAgentId: null);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OwnerRequired, result.Error!.Code);
    }

    [Fact]
    public void MarkInsufficient_requires_a_reason()
    {
        var result = CaseStateMachine.Validate(
            CaseStage.InProgress, CaseTransitionTrigger.MarkInsufficient, CaseActor.ValidationAgent, null, Owner);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ReasonRequired, result.Error!.Code);
    }

    [Fact]
    public void Only_the_owner_actor_may_mark_a_case_sufficient()
    {
        var applicantAttempt = CaseStateMachine.Validate(
            CaseStage.InProgress, CaseTransitionTrigger.MarkSufficient, CaseActor.Applicant, null, Owner);

        Assert.True(applicantAttempt.IsFailure);
        Assert.Equal(ErrorCodes.Forbidden, applicantAttempt.Error!.Code);

        var ownerAttempt = CaseStateMachine.Validate(
            CaseStage.InProgress, CaseTransitionTrigger.MarkSufficient, CaseActor.ValidationAgent, null, Owner);

        Assert.True(ownerAttempt.IsSuccess);
    }

    [Fact]
    public void Admin_may_force_any_declared_transition()
    {
        var result = CaseStateMachine.Validate(
            CaseStage.Pending, CaseTransitionTrigger.HandToQa, CaseActor.Admin, "window elapsed", Owner);

        Assert.True(result.IsSuccess);
        Assert.Equal(CaseStage.HandedToQa, result.Value.To);
    }

    [Fact]
    public void Terminal_stages_reject_every_trigger()
    {
        foreach (var stage in new[] { CaseStage.Finalised, CaseStage.HandedToQa })
        {
            var result = CaseStateMachine.Validate(
                stage, CaseTransitionTrigger.MarkSufficient, CaseActor.ValidationAgent, null, Owner);

            Assert.True(result.IsFailure);
            Assert.Equal(ErrorCodes.InvalidTransition, result.Error!.Code);
        }
    }

    [Fact]
    public void Undeclared_transition_is_rejected_with_the_allowed_list()
    {
        var result = CaseStateMachine.Validate(
            CaseStage.Submitted, CaseTransitionTrigger.Finalise, CaseActor.ValidationAgent, null, Owner);

        Assert.True(result.IsFailure);
        Assert.Contains("Activate", result.Error!.Message);
    }

    [Fact]
    public void Finalise_closes_a_sufficient_case_for_the_desk_but_not_for_an_imt_agent()
    {
        var ownerAttempt = CaseStateMachine.Validate(
            CaseStage.Sufficient, CaseTransitionTrigger.Finalise, CaseActor.ValidationAgent, null, Owner);

        Assert.True(ownerAttempt.IsSuccess);
        Assert.Equal(CaseStage.Finalised, ownerAttempt.Value.To);

        var imtAttempt = CaseStateMachine.Validate(
            CaseStage.Sufficient, CaseTransitionTrigger.Finalise, CaseActor.ImtAgent, null, Owner);

        Assert.True(imtAttempt.IsFailure);
        Assert.Equal(ErrorCodes.Forbidden, imtAttempt.Error!.Code);
    }

    [Fact]
    public void Rejecting_corrections_returns_the_case_to_pending()
    {
        var result = CaseStateMachine.Validate(
            CaseStage.UnderReview, CaseTransitionTrigger.RejectCorrections, CaseActor.ValidationAgent,
            "still missing the transcript", Owner);

        Assert.True(result.IsSuccess);
        Assert.Equal(CaseStage.Pending, result.Value.To);
    }
}
