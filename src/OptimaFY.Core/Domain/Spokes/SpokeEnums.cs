namespace OptimaFY.Core.Domain.Spokes;

/// <summary>
/// The three families the hub-and-spoke figure was drawn with. <b>Not</b> the identity of a check: a case
/// dispatches check codes (see <see cref="CheckPlan"/>) and this enum survives only as the vocabulary of
/// the legacy <c>/spokes/{spoke}</c> routes and of commands published before check codes existed.
/// New code must use <see cref="CheckFamily"/> and a check code.
/// </summary>
public enum SpokeType : byte
{
    Education = 1,
    Employment = 2,
    Certification = 3,
}

/// <summary>Spoke level stages (hub-and-spoke figure).</summary>
public enum SpokeStage : byte
{
    DataValidation = 1,
    Insufficiency = 2,
    Verification = 3,
    Completed = 4,
}

/// <summary>Operational status inside a spoke stage. Every status maps to exactly one stage.</summary>
public enum SpokeStatusId : byte
{
    None = 0,

    // Data Validation
    MlrGap = 1,
    MlrMet = 2,
    AwaitingRevalidation = 3,

    // Insufficiency
    ApplicantFixes = 4,

    // Verification
    VerificationInProgress = 5,

    // Completed
    VerificationComplete = 6,
}

public enum SpokeTransitionTrigger : byte
{
    /// <summary>Data validation found an MRL gap (missing/incorrect document or data).</summary>
    RecordMlrGap = 1,

    /// <summary>Data validation passed the minimum requirement level.</summary>
    RecordMlrMet = 2,

    /// <summary>The applicant supplied the fixes, the check returns to data validation.</summary>
    RecordCorrections = 3,

    /// <summary>The external verification engine delivered a terminal result.</summary>
    CompleteWithResult = 4,
}

/// <summary>Result of a single check. UTV = unable to verify.</summary>
public enum CheckResult : byte
{
    None = 0,
    Positive = 1,
    Negative = 2,
    Utv = 3,
}

/// <summary>Case level report composed from all terminal checks ("Final Aggregation &amp; Closure").</summary>
public enum CaseReportOutcome : byte
{
    Pending = 0,
    Positive = 1,
    Negative = 2,
    Utv = 3,
}

public static class SpokeStatusCatalog
{
    private static readonly Dictionary<SpokeStatusId, SpokeStage> StatusToStage = new()
    {
        [SpokeStatusId.None] = SpokeStage.DataValidation,
        [SpokeStatusId.MlrGap] = SpokeStage.DataValidation,
        [SpokeStatusId.MlrMet] = SpokeStage.DataValidation,
        [SpokeStatusId.AwaitingRevalidation] = SpokeStage.DataValidation,
        [SpokeStatusId.ApplicantFixes] = SpokeStage.Insufficiency,
        [SpokeStatusId.VerificationInProgress] = SpokeStage.Verification,
        [SpokeStatusId.VerificationComplete] = SpokeStage.Completed,
    };

    public static SpokeStage StageOf(SpokeStatusId status) =>
        StatusToStage.TryGetValue(status, out var stage)
            ? stage
            : throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown spoke status.");

    public static bool IsTerminal(SpokeStage stage) => stage == SpokeStage.Completed;

    public static bool IsTerminal(CheckResult result) => result != CheckResult.None;

    public static CheckResult ToCheckResult(CaseReportOutcome outcome) => outcome switch
    {
        CaseReportOutcome.Positive => CheckResult.Positive,
        CaseReportOutcome.Negative => CheckResult.Negative,
        CaseReportOutcome.Utv => CheckResult.Utv,
        _ => CheckResult.None,
    };
}
