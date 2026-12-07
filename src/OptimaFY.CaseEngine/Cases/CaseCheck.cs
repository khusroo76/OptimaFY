using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// One check of a case. The check code is the identity and the family is only how the check is grouped and
/// reported, so a case may run several checks of the same family without them colliding. The spoke owns
/// the stage machine; the case keeps this projection so aggregation never has to call another service.
/// </summary>
public sealed class CaseCheck
{
    private CaseCheck()
    {
    }

    public CaseCheck(CheckPlan plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);

        CheckCode = plan.CheckCode;
        Family = CheckFamily.Normalise(plan.Family);
        Stage = SpokeStage.DataValidation;
        Status = SpokeStatusId.None;
        StartedAt = now;
    }

    public Guid CaseId { get; set; }

    /// <summary>The identity of the check: what the client's configuration adopted, e.g. <c>DEGREE_ATTESTATION</c>.</summary>
    public string CheckCode { get; private set; } = string.Empty;

    /// <summary>Reporting bucket only (Education, Employment, …). Free text: families are not a closed list.</summary>
    public string Family { get; private set; } = CheckFamily.Other;

    public SpokeStage Stage { get; private set; }

    public SpokeStatusId Status { get; private set; }

    public CheckResult Result { get; private set; }

    public string? MlrGapReason { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public bool IsTerminal => Stage == SpokeStage.Completed;

    public bool RecordMlrGap(string reason, DateTimeOffset now)
    {
        if (IsTerminal)
        {
            return false;
        }

        MlrGapReason = reason;
        Stage = SpokeStage.DataValidation;
        Status = SpokeStatusId.MlrGap;
        return true;
    }

    public bool RecordMlrMet(DateTimeOffset _)
    {
        if (IsTerminal)
        {
            return false;
        }

        MlrGapReason = null;
        Stage = SpokeStage.Verification;
        Status = SpokeStatusId.VerificationInProgress;
        return true;
    }

    public bool RecordCorrections(DateTimeOffset _)
    {
        if (IsTerminal)
        {
            return false;
        }

        Stage = SpokeStage.DataValidation;
        Status = SpokeStatusId.AwaitingRevalidation;
        MlrGapReason = null;
        return true;
    }

    public bool Complete(CheckResult result, DateTimeOffset now)
    {
        if (IsTerminal || result == CheckResult.None)
        {
            return false;
        }

        Result = result;
        Stage = SpokeStage.Completed;
        Status = SpokeStatusId.VerificationComplete;
        CompletedAt = now;
        return true;
    }
}
