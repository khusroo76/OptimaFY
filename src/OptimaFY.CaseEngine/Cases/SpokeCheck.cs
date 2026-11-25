using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// One of the three parallel checks. The spoke owns its own stage machine; the case only keeps
/// this projection so aggregation can be decided without calling another service.
/// </summary>
public sealed class SpokeCheck
{
    private SpokeCheck()
    {
    }

    public SpokeCheck(SpokeType type, DateTimeOffset now)
    {
        Type = type;
        Stage = SpokeStage.DataValidation;
        Status = SpokeStatusId.None;
        StartedAt = now;
    }

    public Guid CaseId { get; set; }

    public SpokeType Type { get; private set; }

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
