namespace OptimaFY.Core.Domain.Cases;

/// <summary>
/// Case level stages (BRD v1.3 §4 "Status and Ownership Matrix" + workflow figure).
/// Values are persisted as TINYINT and must never be renumbered.
/// </summary>
public enum CaseStage : byte
{
    /// <summary>Applicant submitted the case, not yet assigned.</summary>
    Submitted = 1,

    /// <summary>System auto-assigned the case to a Validation Agent ("In Progress - Agent Review").</summary>
    InProgress = 2,

    /// <summary>Insufficiency raised, waiting for the applicant (portal: "Pending (Action Required)").</summary>
    Pending = 3,

    /// <summary>Applicant submitted corrections, the owner agent is reviewing them.</summary>
    UnderReview = 4,

    /// <summary>Validation complete, no open insufficiency. Awaiting report finalisation.</summary>
    Sufficient = 5,

    /// <summary>Report finalised and the case closed. Read-only; the last stage of the PSV lifecycle.</summary>
    Finalised = 6,

    /// <summary>Insufficiency fulfilment unsuccessful / 21 working days elapsed. Terminal.</summary>
    HandedToQa = 7,

    /// <summary>
    /// OptimumCore deactivated the client this case belongs to. Terminal, and the only stage a case
    /// reaches without the desk deciding it: deactivating a client deactivates its in-flight cases.
    /// </summary>
    Cancelled = 8,
}

/// <summary>
/// Operational status scoped to a stage (the hub-and-spoke figure's sub-states).
/// Numeric ranges are grouped per stage so a status can never be confused with another stage's status.
/// </summary>
public enum CaseStatusId : byte
{
    None = 0,

    // In Progress
    AgentReview = 1,
    ParallelChecksRunning = 2,
    AggregationPending = 3,
    Aggregated = 4,

    // Pending - mirrors the eight insufficiency statuses (authoritative copy lives in InsuffEngine)
    InsufficiencyIdentified = 11,
    RaisedToApplicant = 12,
    FollowUp1Issued = 13,
    FollowUp2Issued = 14,
    ResponseReceived = 15,
    Resolved = 16,
    Returned = 17,
    FulfilmentUnsuccessful = 18,

    // Under Review
    CorrectionsReceived = 21,

    // Sufficient
    AwaitingFinalisation = 31,

    // Cancelled - the client was deactivated while the case was in flight
    ClientDeactivated = 41,
}

public enum CaseTransitionTrigger : byte
{
    Activate = 1,
    MarkInsufficient = 2,
    SubmitCorrections = 3,
    RejectCorrections = 4,
    AcceptCorrections = 5,
    MarkSufficient = 6,
    Finalise = 7,
    HandToQa = 8,

    /// <summary>System-initiated: the client was deactivated, so every in-flight case is closed with it.</summary>
    Cancel = 9,
}

/// <summary>Who is allowed to drive a transition (BRD §9 permission matrix).</summary>
public enum CaseActor : byte
{
    System = 1,
    Applicant = 2,
    ValidationAgent = 3,
    ImtAgent = 4,
    TeamLeader = 5,

    /// <summary>
    /// Machine actor for the client-facing egress. No case transition is granted to it: since C0 the
    /// case is finalised by the desk, there is no external handover to drive.
    /// </summary>
    Integration = 6,
    Admin = 7,

    /// <summary>
    /// Read-only client observer. Like <see cref="Integration"/> it is granted no case transition:
    /// a key account manager reads the cases of the clients it owns and nothing more. Its visibility
    /// is scoped by <c>CaseFile.CustomerId</c>, never by the transition matrix.
    /// </summary>
    KeyAccountManager = 8,

    /// <summary>
    /// The external PRO: a partner officer who signs in with a PRO code and owns no caseload. Like
    /// <see cref="KeyAccountManager"/> it drives no case transition; the member exists so a PRO token maps
    /// onto one actor instead of falling through to <see cref="System"/>, the highest-privilege actor.
    /// </summary>
    Pro = 9,
}

/// <summary>Validation outcome is a field on the case, not a status (BRD §7).</summary>
public enum ValidationOutcome : byte
{
    Unset = 0,
    Sufficient = 1,
    Insufficient = 2,
}

/// <summary>What the applicant sees in the IMS portal.</summary>
public enum PortalStatus : byte
{
    ApplicationInProgress = 1,
    PendingActionRequired = 2,
    Closed = 3,
}

public static class CaseStatusCatalog
{
    private static readonly Dictionary<CaseStatusId, CaseStage> StatusToStage = new()
    {
        [CaseStatusId.None] = CaseStage.Submitted,
        [CaseStatusId.AgentReview] = CaseStage.InProgress,
        [CaseStatusId.ParallelChecksRunning] = CaseStage.InProgress,
        [CaseStatusId.AggregationPending] = CaseStage.InProgress,
        [CaseStatusId.Aggregated] = CaseStage.InProgress,
        [CaseStatusId.InsufficiencyIdentified] = CaseStage.Pending,
        [CaseStatusId.RaisedToApplicant] = CaseStage.Pending,
        [CaseStatusId.FollowUp1Issued] = CaseStage.Pending,
        [CaseStatusId.FollowUp2Issued] = CaseStage.Pending,
        [CaseStatusId.ResponseReceived] = CaseStage.Pending,
        [CaseStatusId.Resolved] = CaseStage.Pending,
        [CaseStatusId.Returned] = CaseStage.Pending,
        [CaseStatusId.FulfilmentUnsuccessful] = CaseStage.Pending,
        [CaseStatusId.CorrectionsReceived] = CaseStage.UnderReview,
        [CaseStatusId.AwaitingFinalisation] = CaseStage.Sufficient,
        [CaseStatusId.ClientDeactivated] = CaseStage.Cancelled,
    };

    public static CaseStage StageOf(CaseStatusId status) =>
        StatusToStage.TryGetValue(status, out var stage)
            ? stage
            : throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown case status.");

    public static bool IsValidFor(CaseStage stage, CaseStatusId status) =>
        status == CaseStatusId.None || StageOf(status) == stage;

    public static CaseStatusId DefaultFor(CaseStage stage) => stage switch
    {
        CaseStage.Submitted => CaseStatusId.None,
        CaseStage.InProgress => CaseStatusId.AgentReview,
        CaseStage.Pending => CaseStatusId.InsufficiencyIdentified,
        CaseStage.UnderReview => CaseStatusId.CorrectionsReceived,
        CaseStage.Sufficient => CaseStatusId.AwaitingFinalisation,
        CaseStage.Finalised => CaseStatusId.None,
        CaseStage.HandedToQa => CaseStatusId.None,
        CaseStage.Cancelled => CaseStatusId.ClientDeactivated,
        _ => CaseStatusId.None,
    };

    public static PortalStatus ToPortalStatus(CaseStage stage) => stage switch
    {
        CaseStage.Pending => PortalStatus.PendingActionRequired,
        CaseStage.Finalised or CaseStage.HandedToQa or CaseStage.Cancelled => PortalStatus.Closed,
        _ => PortalStatus.ApplicationInProgress,
    };

    /// <summary>Maps an InsuffEngine status id onto the mirrored case status.</summary>
    public static CaseStatusId FromInsufficiencyStatus(byte insufficiencyStatus) => insufficiencyStatus switch
    {
        1 => CaseStatusId.InsufficiencyIdentified,
        2 => CaseStatusId.RaisedToApplicant,
        3 => CaseStatusId.FollowUp1Issued,
        4 => CaseStatusId.FollowUp2Issued,
        5 => CaseStatusId.ResponseReceived,
        6 => CaseStatusId.Resolved,
        7 => CaseStatusId.Returned,
        8 => CaseStatusId.FulfilmentUnsuccessful,
        // 9 = handed to QA (BRD §6.5). A case status cannot express a stage change, so the handover travels
        // on the dedicated insuff.handed-to-qa event instead of this mirror.
        _ => CaseStatusId.InsufficiencyIdentified,
    };
}
