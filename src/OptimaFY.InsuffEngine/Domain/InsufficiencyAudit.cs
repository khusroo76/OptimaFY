using OptimaFY.Core.Domain.Insufficiency;

namespace OptimaFY.InsuffEngine.Domain;

/// <summary>
/// A marker an operator puts on an insufficiency so the worklist can be triaged (IMS "my queue" chips).
/// It is deliberately <em>not</em> part of the eight-status lifecycle: the status says where the
/// applicant's response stands, the mark says what the IMT desk is doing about it.
/// </summary>
public enum InsufficiencyMark : byte
{
    /// <summary>No mark.</summary>
    None = 0,

    /// <summary>An agent has read the item and taken it into their day.</summary>
    Acknowledged = 1,

    /// <summary>An agent is actively working it (calling, chasing evidence).</summary>
    UnderReview = 2,

    /// <summary>Escalated for a supervisor: something about the gap or the contact details is wrong.</summary>
    Flagged = 3,
}

/// <summary>
/// The closed vocabulary of the audit trail. Clients and reports branch on these strings, so a value is
/// never renamed — a new kind of event gets a new constant.
/// </summary>
public static class InsufficiencyAuditActions
{
    public const string Raised = "raised";
    public const string StatusChanged = "status-changed";
    public const string AttemptRecorded = "attempt-recorded";
    public const string NotificationDispatched = "notification-dispatched";
    public const string NotificationOutcome = "notification-outcome";
    public const string EvidenceAttached = "evidence-attached";
    public const string Assigned = "assigned";
    public const string AssignmentCleared = "assignment-cleared";
    public const string Marked = "marked";
    public const string MarkCleared = "mark-cleared";
    public const string BandChanged = "sla-band-changed";
    public const string ClockPaused = "clock-paused";
    public const string ClockResumed = "clock-resumed";
    public const string ClockClosed = "clock-closed";
}

/// <summary>
/// One line of the insufficiency audit trail: who did what, when, from which status to which status, and
/// which attempt/evidence it refers to. Rows are append-only — nothing in the API updates or deletes
/// them — and they are written inside the same transaction as the change they describe, so a front-end
/// that reads the trail can never see a state the trail does not explain.
/// </summary>
public sealed class InsufficiencyAuditEntry
{
    /// <summary>Time-ordered id, so two lines written in the same instant still sort in insertion order.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid InsufficiencyId { get; set; }

    public Guid CaseId { get; set; }

    /// <summary>One of <see cref="InsufficiencyAuditActions"/>.</summary>
    public string Action { get; set; } = string.Empty;

    public InsufficiencyStatusId? FromStatus { get; set; }

    public InsufficiencyStatusId? ToStatus { get; set; }

    /// <summary>Employee code / applicant subject / <c>system</c> — whatever the caller was authenticated as.</summary>
    public string Actor { get; set; } = "system";

    public DateTimeOffset OccurredAt { get; set; }

    public int? AttemptNumber { get; set; }

    public Guid? EvidenceId { get; set; }

    /// <summary>Free text (outcome, provider message id, reassignment source, mark reason).</summary>
    public string? Note { get; set; }
}
