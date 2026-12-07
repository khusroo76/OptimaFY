using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.SpokeEngine.Domain;

/// <summary>
/// One check owned by the SpokeEngine. The spoke drives its own stage machine
/// (Data validation -&gt; Insufficiency -&gt; Verification -&gt; Completed) and publishes
/// every change so CaseEngine can project and aggregate it.
/// </summary>
public sealed class SpokeCheckRecord
{
    public Guid CaseId { get; set; }

    public string ReferenceNumber { get; set; } = string.Empty;

    /// <summary>
    /// The identity of the check, e.g. <c>DEGREE_ATTESTATION</c>. Not a family and not a position in a
    /// list of three: the case decides which checks run and names each of them.
    /// </summary>
    public string CheckCode { get; set; } = string.Empty;

    /// <summary>Reporting bucket (Education, Employment, …). Free text, carried for grouping only.</summary>
    public string Family { get; set; } = CheckFamily.Other;

    public SpokeStage Stage { get; private set; } = SpokeStage.DataValidation;

    public SpokeStatusId Status { get; private set; } = SpokeStatusId.None;

    public CheckResult Result { get; private set; } = CheckResult.None;

    public string? MlrGapReason { get; private set; }

    public int Attempt { get; private set; } = 1;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset LastUpdatedAt { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public bool IsTerminal => Stage == SpokeStage.Completed;

    public static SpokeCheckRecord Start(
        Guid caseId,
        string referenceNumber,
        CheckPlan plan,
        DateTimeOffset now) => new()
        {
            CaseId = caseId,
            ReferenceNumber = referenceNumber,
            CheckCode = plan.CheckCode,
            Family = CheckFamily.Normalise(plan.Family),
            Stage = SpokeStage.DataValidation,
            Status = SpokeStatusId.None,
            StartedAt = now,
            LastUpdatedAt = now,
        };

    /// <summary>Data validation found missing/incorrect data; the applicant must fix it.</summary>
    public bool RecordMlrGap(string reason, DateTimeOffset now)
    {
        if (IsTerminal)
        {
            return false;
        }

        MlrGapReason = reason;
        Stage = SpokeStage.DataValidation;
        Status = SpokeStatusId.MlrGap;
        LastUpdatedAt = now;
        return true;
    }

    public bool RecordMlrMet(DateTimeOffset now)
    {
        if (IsTerminal || Stage == SpokeStage.Verification)
        {
            return false;
        }

        MlrGapReason = null;
        Stage = SpokeStage.Verification;
        Status = SpokeStatusId.VerificationInProgress;
        LastUpdatedAt = now;
        return true;
    }

    /// <summary>The applicant delivered the fixes; the check returns to data validation.</summary>
    public bool ApplyCorrections(DateTimeOffset now)
    {
        if (IsTerminal)
        {
            return false;
        }

        Stage = SpokeStage.DataValidation;
        Status = SpokeStatusId.AwaitingRevalidation;
        MlrGapReason = null;
        Attempt++;
        LastUpdatedAt = now;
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
        LastUpdatedAt = now;
        return true;
    }

    /// <summary>Stage/status pair written by the API when a result arrives without a prior MLR step.</summary>
    public void ForceVerificationStage(DateTimeOffset now)
    {
        if (IsTerminal)
        {
            return;
        }

        Stage = SpokeStage.Verification;
        Status = SpokeStatusId.VerificationInProgress;
        LastUpdatedAt = now;
    }
}
