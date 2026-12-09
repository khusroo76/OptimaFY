using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.StateMachine;

namespace OptimaFY.CaseEngine.Cases;

public sealed partial class CaseFile
{
    /// <summary>
    /// Submitted -&gt; InProgress: pins the case to the client's configuration, creates the checks that
    /// configuration names and dispatches them.
    /// </summary>
    public Result Activate(DateTimeOffset now, CaseConfigurationSnapshot? configuration = null)
    {
        var transition = TryTransition(CaseTransitionTrigger.Activate, CaseActor.System, null);

        if (transition.IsFailure)
        {
            return transition;
        }

        if (configuration is not null)
        {
            PinConfiguration(configuration, now);
        }

        ActivatedAt = now;
        MoveTo(CaseStage.InProgress, CaseStatusId.ParallelChecksRunning, now);

        Raise(Topics.CaseEvents, EventTypes.CaseActivated,
            new CaseActivatedPayload(Id, OwnerAgentId, now, CustomerId));

        StartChecks(now);

        return Result.Ok();
    }

    /// <summary>
    /// Any live stage -&gt; Cancelled. Driven by OptimumCore when a client is deactivated: the client may
    /// not receive cases, so it may not keep running them either. Every check that has not reported is
    /// left as it stands (it is never marked terminal), which is why the case can be cancelled with the
    /// checks mid-flight.
    /// </summary>
    public Result Cancel(string reason, CaseActor actor, DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.Cancel, actor, reason);

        if (transition.IsFailure)
        {
            return transition;
        }

        CancelledReason = reason.Trim();

        MoveTo(CaseStage.Cancelled, CaseStatusId.ClientDeactivated, now);

        Raise(Topics.CaseEvents, EventTypes.CaseCancelled,
            new CaseCancelledPayload(Id, CancelledReason, now));

        return Result.Ok();
    }

    public Result MarkInsufficient(string reason, CaseActor actor, DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.MarkInsufficient, actor, reason);

        if (transition.IsFailure)
        {
            return transition;
        }

        InsufficiencyReason = reason;
        InsufficiencyRaisedAt = now;
        Outcome = ValidationOutcome.Insufficient;

        MoveTo(CaseStage.Pending, CaseStatusId.RaisedToApplicant, now);

        Raise(Topics.CaseEvents, EventTypes.CaseInsufficiencyMarked,
            new CaseInsufficiencyPayload(
                Id, reason, OwnerAgentId, now, CustomerId, ApplicantEmail, ApplicantPhone, ApplicantName));

        return Result.Ok();
    }

    public Result SubmitCorrections(DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.SubmitCorrections, CaseActor.Applicant, null);

        if (transition.IsFailure)
        {
            return transition;
        }

        MoveTo(CaseStage.UnderReview, CaseStatusId.CorrectionsReceived, now);

        Raise(Topics.CaseEvents, EventTypes.CaseCorrectionsSubmitted, new CaseCorrectionsPayload(Id, null, now));

        return Result.Ok();
    }

    public Result RejectCorrections(string reason, CaseActor actor, DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.RejectCorrections, actor, reason);

        if (transition.IsFailure)
        {
            return transition;
        }

        InsufficiencyReason = reason;
        MoveTo(CaseStage.Pending, CaseStatusId.RaisedToApplicant, now);

        Raise(Topics.CaseEvents, EventTypes.CaseCorrectionsRejected,
            new CaseCorrectionsPayload(Id, reason, now));

        return Result.Ok();
    }

    public Result AcceptCorrections(DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.AcceptCorrections, CaseActor.ValidationAgent, null);

        if (transition.IsFailure)
        {
            return transition;
        }

        Outcome = ValidationOutcome.Sufficient;
        MoveTo(CaseStage.Sufficient, CaseStatusId.AwaitingFinalisation, now);

        Raise(Topics.CaseEvents, EventTypes.CaseCorrectionsAccepted, new CaseCorrectionsPayload(Id, null, now));

        return Result.Ok();
    }

    /// <summary>Only legal once every check is terminal: the report is composed from them.</summary>
    public Result MarkSufficient(CaseActor actor, DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.MarkSufficient, actor, null);

        if (transition.IsFailure)
        {
            return transition;
        }

        if (Checks.Count == 0)
        {
            return Result.Fail(ErrorCodes.ChecksNotStarted,
                "The case's checks must be dispatched before it can be closed.");
        }

        if (!Checks.All(check => check.IsTerminal))
        {
            return Result.Fail(ErrorCodes.ChecksNotTerminal,
                "Every check must reach a terminal result before the case can be marked sufficient.");
        }

        Outcome = ValidationOutcome.Sufficient;
        MoveTo(CaseStage.Sufficient, CaseStatusId.AwaitingFinalisation, now);

        Raise(Topics.CaseEvents, EventTypes.CaseMarkedSufficient,
            new CaseMarkedSufficientPayload(Id, ReportOutcome, now));

        return Result.Ok();
    }

    /// <summary>
    /// Sufficient -> Finalised: the report is finalised and the case becomes read-only. This is the last
    /// step of the lifecycle; no external system receives the case, so nothing is published beyond the
    /// case event itself.
    /// </summary>
    public Result Finalise(CaseActor actor, DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.Finalise, actor, null);

        if (transition.IsFailure)
        {
            return transition;
        }

        MoveTo(CaseStage.Finalised, CaseStatusId.None, now);

        Raise(Topics.CaseEvents, EventTypes.CaseFinalised, new CaseClosedPayload(Id, CaseStage.Finalised, now));

        return Result.Ok();
    }

    public Result HandToQa(string reason, CaseActor actor, DateTimeOffset now)
    {
        var transition = TryTransition(CaseTransitionTrigger.HandToQa, actor, reason);

        if (transition.IsFailure)
        {
            return transition;
        }

        MoveTo(CaseStage.HandedToQa, CaseStatusId.None, now);

        Raise(Topics.CaseEvents, EventTypes.CaseHandedToQa, new CaseClosedPayload(Id, CaseStage.HandedToQa, now));

        return Result.Ok();
    }

    private Result<CaseTransitionDefinition> TryTransition(
        CaseTransitionTrigger trigger,
        CaseActor actor,
        string? reason) =>
        CaseStateMachine.Validate(Stage, trigger, actor, reason, OwnerAgentId);

    private void MoveTo(CaseStage stage, CaseStatusId status, DateTimeOffset now)
    {
        var previous = Stage;

        Stage = stage;
        Status = status;
        LastTransitionAt = now;

        if (CaseStateMachine.IsTerminal(stage))
        {
            ClosedAt = now;
        }

        Raise(Topics.CaseEvents, EventTypes.CaseStatusChanged, new CaseStatusChangedPayload(
            Id, previous, stage, status, CaseStatusCatalog.ToPortalStatus(stage), now));
    }
}
