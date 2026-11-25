using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.Core.StateMachine;

public sealed record SpokeTransitionDefinition(
    SpokeStatusId From,
    SpokeStatusId To,
    SpokeTransitionTrigger Trigger,
    string Description);

/// <summary>
/// Hub-and-spoke figure, spoke level machine:
///   DataValidation --MlrGap--&gt; Insufficiency --Corrections--&gt; DataValidation
///   DataValidation --MlrMet--&gt; Verification --Result--&gt; Completed (terminal, immutable result).
/// </summary>
public static class SpokeStateMachine
{
    public static readonly IReadOnlyList<SpokeTransitionDefinition> Transitions =
    [
        new(SpokeStatusId.MlrGap, SpokeStatusId.ApplicantFixes, SpokeTransitionTrigger.RecordMlrGap,
            "MRL gap detected: the check moves to insufficiency and waits for the applicant."),
        new(SpokeStatusId.AwaitingRevalidation, SpokeStatusId.ApplicantFixes, SpokeTransitionTrigger.RecordMlrGap,
            "The fix did not close the gap: the check moves back to insufficiency."),
        new(SpokeStatusId.None, SpokeStatusId.ApplicantFixes, SpokeTransitionTrigger.RecordMlrGap,
            "A gap found on the first data validation pass."),
        new(SpokeStatusId.MlrGap, SpokeStatusId.VerificationInProgress, SpokeTransitionTrigger.RecordMlrMet,
            "MRL met: the check starts verification."),
        new(SpokeStatusId.MlrMet, SpokeStatusId.VerificationInProgress, SpokeTransitionTrigger.RecordMlrMet,
            "Data validation passed: the check starts verification."),
        new(SpokeStatusId.AwaitingRevalidation, SpokeStatusId.VerificationInProgress, SpokeTransitionTrigger.RecordMlrMet,
            "The applicant's fix closed the gap: verification starts."),
        new(SpokeStatusId.None, SpokeStatusId.VerificationInProgress, SpokeTransitionTrigger.RecordMlrMet,
            "Data validation passed on the first pass."),
        new(SpokeStatusId.ApplicantFixes, SpokeStatusId.AwaitingRevalidation, SpokeTransitionTrigger.RecordCorrections,
            "The applicant supplied the fixes; the check returns to data validation."),
        new(SpokeStatusId.VerificationInProgress, SpokeStatusId.VerificationComplete, SpokeTransitionTrigger.CompleteWithResult,
            "The verification engine delivered a terminal result."),
    ];

    public static bool IsTerminal(SpokeStatusId status) => status == SpokeStatusId.VerificationComplete;

    public static Result<SpokeTransitionDefinition> Validate(SpokeStatusId from, SpokeTransitionTrigger trigger)
    {
        if (IsTerminal(from))
        {
            return Result<SpokeTransitionDefinition>.Fail(ErrorCodes.ResultImmutable,
                "The check is completed; its result can no longer change.");
        }

        var definition = Transitions.FirstOrDefault(t => t.From == from && t.Trigger == trigger);
        if (definition is null)
        {
            return Result<SpokeTransitionDefinition>.Fail(ErrorCodes.InvalidTransition,
                $"Transition '{trigger}' is not allowed from spoke status '{from}'.");
        }

        return Result<SpokeTransitionDefinition>.Ok(definition);
    }

    public static Result<SpokeStatusId> Apply(SpokeStatusId from, SpokeTransitionTrigger trigger) =>
        Validate(from, trigger).Match(
            definition => Result<SpokeStatusId>.Ok(definition.To),
            error => Result<SpokeStatusId>.Fail(error));
}
