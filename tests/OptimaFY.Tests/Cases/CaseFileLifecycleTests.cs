using OptimaFY.CaseEngine.Cases;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using Xunit;

namespace OptimaFY.Tests.Cases;

public sealed class CaseFileLifecycleTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static CaseFile Submitted() => CaseFile.Submit(
        "FY-260302-00001", "applicant-1", "Ada Lovelace", "ada@example.com", "Ada Lovelace", Now);

    private static CaseFile Active()
    {
        var file = Submitted();
        Assert.True(file.Assign("agent-1", Now).IsSuccess);
        Assert.True(file.Activate(Now).IsSuccess);
        file.ClearPendingEvents();

        return file;
    }

    [Fact]
    public void Submit_starts_in_submitted_stage_and_announces_itself()
    {
        var file = Submitted();

        Assert.Equal(CaseStage.Submitted, file.Stage);
        Assert.Equal(CaseStatusId.None, file.Status);
        Assert.Equal(PortalStatus.ApplicationInProgress, file.PortalStatus);
        Assert.False(file.IsTerminal);

        var submitted = Assert.Single(file.PendingEvents);
        Assert.Equal(Topics.CaseEvents, submitted.Topic);
        Assert.Equal(EventTypes.CaseSubmitted, submitted.EventType);
    }

    [Fact]
    public void Activate_without_an_owner_is_rejected_by_the_state_machine()
    {
        var file = Submitted();

        var result = file.Activate(Now);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OwnerRequired, result.Error!.Code);
        Assert.Equal(CaseStage.Submitted, file.Stage);
    }

    [Fact]
    public void Activation_dispatches_the_three_checks_and_mirrors_the_stage()
    {
        var file = Submitted();
        file.Assign("agent-1", Now);
        file.ClearPendingEvents();

        var result = file.Activate(Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(CaseStage.InProgress, file.Stage);
        Assert.Equal(CaseStatusId.ParallelChecksRunning, file.Status);
        Assert.Equal(3, file.SpokeChecks.Count);
        Assert.Equal(Now, file.ChecksStartedAt);

        Assert.Contains(file.PendingEvents, e => e.EventType == EventTypes.CaseActivated);
        Assert.Contains(file.PendingEvents, e => e.EventType == EventTypes.CaseChecksStarted);
        Assert.Equal(3, file.PendingEvents.Count(e => e.Topic == Topics.SpokeCommands));
    }

    [Fact]
    public void Insufficiency_requires_a_reason_and_flips_the_portal_status()
    {
        var file = Active();

        var withoutReason = file.MarkInsufficient("   ", CaseActor.ValidationAgent, Now);
        Assert.Equal(ErrorCodes.ReasonRequired, withoutReason.Error!.Code);

        var raised = file.MarkInsufficient("Bank statements missing", CaseActor.ValidationAgent, Now);

        Assert.True(raised.IsSuccess);
        Assert.Equal(CaseStage.Pending, file.Stage);
        Assert.Equal(CaseStatusId.RaisedToApplicant, file.Status);
        Assert.Equal(ValidationOutcome.Insufficient, file.Outcome);
        Assert.Equal(PortalStatus.PendingActionRequired, file.PortalStatus);
    }

    [Fact]
    public void Applicant_corrections_return_the_case_to_review()
    {
        var file = Active();
        file.MarkInsufficient("Missing payslips", CaseActor.ValidationAgent, Now);

        Assert.True(file.SubmitCorrections(Now).IsSuccess);
        Assert.Equal(CaseStage.UnderReview, file.Stage);
        Assert.Equal(CaseStatusId.CorrectionsReceived, file.Status);

        Assert.True(file.AcceptCorrections(Now).IsSuccess);
        Assert.Equal(CaseStage.Sufficient, file.Stage);
        Assert.Equal(ValidationOutcome.Sufficient, file.Outcome);
    }

    [Fact]
    public void Rejecting_corrections_returns_to_pending_and_requires_a_reason()
    {
        var file = Active();
        file.MarkInsufficient("Missing payslips", CaseActor.ValidationAgent, Now);
        file.SubmitCorrections(Now);

        var rejected = file.RejectCorrections("Still missing February", CaseActor.ValidationAgent, Now);

        Assert.True(rejected.IsSuccess);
        Assert.Equal(CaseStage.Pending, file.Stage);
        Assert.Equal("Still missing February", file.InsufficiencyReason);
    }

    [Fact]
    public void Imt_agent_may_not_mark_a_case_sufficient()
    {
        var file = Active();

        var result = file.MarkSufficient(CaseActor.ImtAgent, Now);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Forbidden, result.Error!.Code);
    }

    [Fact]
    public void Finalising_an_insufficient_case_is_an_invalid_transition()
    {
        var file = Active();
        file.MarkInsufficient("Missing payslips", CaseActor.ValidationAgent, Now);

        var result = file.Finalise(CaseActor.ValidationAgent, Now);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.InvalidTransition, result.Error!.Code);
    }

    [Fact]
    public void A_closed_case_is_read_only()
    {
        var file = Active();
        Complete(file, CheckResult.Positive);
        file.MarkSufficient(CaseActor.ValidationAgent, Now);

        Assert.True(file.Finalise(CaseActor.ValidationAgent, Now).IsSuccess);
        Assert.True(file.IsTerminal);
        Assert.Equal(CaseStage.Finalised, file.Stage);
        Assert.Equal(PortalStatus.Closed, file.PortalStatus);

        Assert.Equal(ErrorCodes.CaseReadOnly, file.Assign("agent-2", Now).Error!.Code);
        Assert.Equal(ErrorCodes.InvalidTransition,
            file.MarkInsufficient("too late", CaseActor.ValidationAgent, Now).Error!.Code);
    }

    [Fact]
    public void Handling_to_QA_closes_the_case()
    {
        var file = Active();
        file.MarkInsufficient("Applicant unreachable", CaseActor.ValidationAgent, Now);

        var result = file.HandToQa("Seven attempts exhausted", CaseActor.ImtAgent, Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(CaseStage.HandedToQa, file.Stage);
        Assert.True(file.IsTerminal);
        Assert.Contains(file.PendingEvents, e => e.EventType == EventTypes.CaseHandedToQa);
    }

    private static void Complete(CaseFile file, CheckResult result)
    {
        foreach (var spoke in new[] { SpokeType.Education, SpokeType.Employment, SpokeType.Certification })
        {
            Assert.True(file.RecordSpokeResult(spoke, result, Now).IsSuccess);
        }
    }
}
