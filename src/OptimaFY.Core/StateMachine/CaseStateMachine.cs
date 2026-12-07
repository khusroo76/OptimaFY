using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;

namespace OptimaFY.Core.StateMachine;

public sealed record CaseTransitionDefinition(
    CaseStage From,
    CaseStage To,
    CaseTransitionTrigger Trigger,
    IReadOnlyList<CaseActor> Actors,
    bool RequiresReason,
    bool RequiresOwner,
    string Description);

/// <summary>
/// The BRD v1.3 §4 case state machine. This is the single source of truth for which stage
/// changes are legal, who may perform them and which evidence they require. Every service
/// that mutates a case must go through <see cref="Validate"/>.
/// </summary>
public static class CaseStateMachine
{
    public static readonly IReadOnlyList<CaseTransitionDefinition> Transitions =
    [
        new(CaseStage.Submitted, CaseStage.InProgress, CaseTransitionTrigger.Activate,
            [CaseActor.System], RequiresReason: false, RequiresOwner: true,
            "System auto-assigns the case to the Validation Agent with the lowest open caseload."),

        new(CaseStage.InProgress, CaseStage.Pending, CaseTransitionTrigger.MarkInsufficient,
            [CaseActor.ValidationAgent, CaseActor.System], RequiresReason: true, RequiresOwner: true,
            "Owner (or a spoke MRL gap) raises an insufficiency; the 21 working day response window starts."),

        new(CaseStage.Pending, CaseStage.UnderReview, CaseTransitionTrigger.SubmitCorrections,
            [CaseActor.Applicant], RequiresReason: false, RequiresOwner: true,
            "Applicant submits the requested corrections; contact attempts and the SLA clock are suspended."),

        new(CaseStage.UnderReview, CaseStage.Pending, CaseTransitionTrigger.RejectCorrections,
            [CaseActor.ValidationAgent], RequiresReason: true, RequiresOwner: true,
            "Owner retains the case and rejects the corrections; the window resumes with the remaining days."),

        new(CaseStage.UnderReview, CaseStage.Sufficient, CaseTransitionTrigger.AcceptCorrections,
            [CaseActor.ValidationAgent], RequiresReason: false, RequiresOwner: true,
            "Owner accepts the corrections; the insufficiencies are resolved."),

        new(CaseStage.InProgress, CaseStage.Sufficient, CaseTransitionTrigger.MarkSufficient,
            [CaseActor.ValidationAgent], RequiresReason: false, RequiresOwner: true,
            "Owner closes validation with no insufficiencies."),

        new(CaseStage.Sufficient, CaseStage.Finalised, CaseTransitionTrigger.Finalise,
            [CaseActor.System, CaseActor.ValidationAgent, CaseActor.TeamLeader], RequiresReason: false,
            RequiresOwner: true,
            "The report is finalised and the case becomes read-only; nothing is handed to an external system."),

        new(CaseStage.Pending, CaseStage.HandedToQa, CaseTransitionTrigger.HandToQa,
            [CaseActor.System, CaseActor.ImtAgent, CaseActor.TeamLeader], RequiresReason: true, RequiresOwner: true,
            "Fulfilment unsuccessful after the 21 working day window: the case leaves OptimaFY to QA."),

        // Client deactivation. OptimumCore drives it through CaseEngine's internal surface, so the actor is
        // always the system; the reason carries the client that was deactivated and why.
        new(CaseStage.Submitted, CaseStage.Cancelled, CaseTransitionTrigger.Cancel,
            [CaseActor.System], RequiresReason: true, RequiresOwner: false,
            "The client was deactivated before the case started running; the case is closed with it."),

        new(CaseStage.InProgress, CaseStage.Cancelled, CaseTransitionTrigger.Cancel,
            [CaseActor.System], RequiresReason: true, RequiresOwner: false,
            "The client was deactivated while the checks were running; the case is closed with it."),

        new(CaseStage.Pending, CaseStage.Cancelled, CaseTransitionTrigger.Cancel,
            [CaseActor.System], RequiresReason: true, RequiresOwner: false,
            "The client was deactivated while the applicant held the case; the case is closed with it."),

        new(CaseStage.UnderReview, CaseStage.Cancelled, CaseTransitionTrigger.Cancel,
            [CaseActor.System], RequiresReason: true, RequiresOwner: false,
            "The client was deactivated while corrections were under review; the case is closed with it."),

        new(CaseStage.Sufficient, CaseStage.Cancelled, CaseTransitionTrigger.Cancel,
            [CaseActor.System], RequiresReason: true, RequiresOwner: false,
            "The client was deactivated before the report was finalised; the case is closed with it."),
    ];

    public static bool IsTerminal(CaseStage stage) =>
        stage is CaseStage.Finalised or CaseStage.HandedToQa or CaseStage.Cancelled;

    /// <summary>
    /// In flight: the case has not reached a terminal stage. This is the definition every guard uses -
    /// a client cannot be orphaned by its key account manager, and a definition cannot be retired, while
    /// a case is still in flight on it.
    /// </summary>
    public static bool IsInFlight(CaseStage stage) => !IsTerminal(stage);

    public static IReadOnlyList<CaseTransitionDefinition> AllowedFrom(CaseStage stage) =>
        Transitions.Where(t => t.From == stage).ToArray();

    public static Result<CaseTransitionDefinition> Validate(
        CaseStage from,
        CaseTransitionTrigger trigger,
        CaseActor actor,
        string? reason,
        string? ownerAgentId)
    {
        var definition = Transitions.FirstOrDefault(t => t.From == from && t.Trigger == trigger);

        if (definition is null)
        {
            var allowed = string.Join(", ", AllowedFrom(from).Select(t => t.Trigger));
            return Result<CaseTransitionDefinition>.Fail(ErrorCodes.InvalidTransition,
                allowed.Length == 0
                    ? $"Stage '{from}' is terminal; no transition is allowed."
                    : $"Transition '{trigger}' is not allowed from stage '{from}'. Allowed: {allowed}.");
        }

        if (actor != CaseActor.Admin && !definition.Actors.Contains(actor))
        {
            return Result<CaseTransitionDefinition>.Fail(ErrorCodes.Forbidden,
                $"Actor '{actor}' may not perform '{trigger}' on a case in stage '{from}'.");
        }

        if (definition.RequiresOwner && string.IsNullOrWhiteSpace(ownerAgentId))
        {
            return Result<CaseTransitionDefinition>.Fail(ErrorCodes.OwnerRequired,
                "The case must have an owner agent before this transition.");
        }

        if (definition.RequiresReason && string.IsNullOrWhiteSpace(reason))
        {
            return Result<CaseTransitionDefinition>.Fail(ErrorCodes.ReasonRequired,
                $"Transition '{trigger}' requires a reason.");
        }

        return Result<CaseTransitionDefinition>.Ok(definition);
    }
}
