using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.StateMachine;

namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// An event that must be written to the outbox in the same transaction as the case change.
/// The aggregate never talks to Kafka; <see cref="CaseService"/> drains this list.
/// </summary>
public sealed record PendingEvent(string Topic, string EventType, object Payload);

/// <summary>
/// The case aggregate (BRD v1.3 §4). All stage changes go through
/// <see cref="CaseStateMachine"/>; nothing here can bypass the permission matrix.
/// </summary>
public sealed partial class CaseFile
{
    private readonly List<PendingEvent> _pending = [];

    private CaseFile()
    {
    }

    public Guid Id { get; private set; }

    public string ReferenceNumber { get; private set; } = string.Empty;

    public string ApplicantId { get; private set; } = string.Empty;

    public string ApplicantName { get; private set; } = string.Empty;

    public string ApplicantEmail { get; private set; } = string.Empty;

    /// <summary>
    /// Applicant's mobile number. The insufficiency follow-ups (SMS, WhatsApp, telephone) are addressed to
    /// it, so it travels on the insufficiency event with the email.
    /// </summary>
    public string? ApplicantPhone { get; private set; }

    public string? SubjectName { get; private set; }

    /// <summary>
    /// Customer (client) the case belongs to. The insuff engine uses it to pick the response window, so
    /// it must be carried on every event that can raise an insufficiency.
    /// </summary>
    public string? CustomerId { get; private set; }

    public CaseStage Stage { get; private set; }

    public CaseStatusId Status { get; private set; }

    public ValidationOutcome Outcome { get; private set; }

    public CaseReportOutcome ReportOutcome { get; private set; }

    public string? OwnerAgentId { get; private set; }

    public DateTimeOffset? OwnerAssignedAt { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateTimeOffset? ChecksStartedAt { get; private set; }

    public DateTimeOffset LastTransitionAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? InsufficiencyReason { get; private set; }

    public DateTimeOffset? InsufficiencyRaisedAt { get; private set; }

    /// <summary>Optimistic concurrency token; two agents cannot decide the same case twice.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public ICollection<SpokeCheck> SpokeChecks { get; private set; } = [];

    public bool IsTerminal => CaseStateMachine.IsTerminal(Stage);

    public PortalStatus PortalStatus => CaseStatusCatalog.ToPortalStatus(Stage);

    public IReadOnlyList<PendingEvent> PendingEvents => _pending;

    public void ClearPendingEvents() => _pending.Clear();

    public static CaseFile Submit(
        string referenceNumber,
        string applicantId,
        string applicantName,
        string applicantEmail,
        string? subjectName,
        DateTimeOffset now,
        string? customerId = null,
        string? applicantPhone = null)
    {
        var file = new CaseFile
        {
            Id = Guid.NewGuid(),
            ReferenceNumber = referenceNumber,
            ApplicantId = applicantId,
            ApplicantName = applicantName,
            ApplicantEmail = applicantEmail,
            ApplicantPhone = string.IsNullOrWhiteSpace(applicantPhone) ? null : applicantPhone.Trim(),
            SubjectName = subjectName,
            CustomerId = string.IsNullOrWhiteSpace(customerId) ? null : customerId.Trim(),
            Stage = CaseStage.Submitted,
            Status = CaseStatusId.None,
            Outcome = ValidationOutcome.Unset,
            ReportOutcome = CaseReportOutcome.Pending,
            SubmittedAt = now,
            LastTransitionAt = now,
        };

        file.Raise(Topics.CaseEvents, EventTypes.CaseSubmitted, new CaseSubmittedPayload(
            file.Id, file.ReferenceNumber, applicantId, applicantName, now));

        return file;
    }

    /// <summary>Assigns (or re-assigns) the owner agent. Only staff may own a case.</summary>
    public Result Assign(string agentId, DateTimeOffset now)
    {
        if (IsTerminal)
        {
            return Result.Fail(ErrorCodes.CaseReadOnly, "A closed case cannot be reassigned.");
        }

        if (string.IsNullOrWhiteSpace(agentId))
        {
            return Result.Fail(ErrorCodes.ValidationFailed, "An agent id is required.");
        }

        if (string.Equals(OwnerAgentId, agentId, StringComparison.Ordinal))
        {
            return Result.Fail(ErrorCodes.OwnerUnchanged, $"Case is already owned by agent '{agentId}'.");
        }

        var previous = OwnerAgentId;

        OwnerAgentId = agentId;
        OwnerAssignedAt = now;
        LastTransitionAt = now;

        Raise(Topics.CaseEvents,
            previous is null ? EventTypes.CaseAssigned : EventTypes.CaseReassigned,
            new CaseAssignedPayload(Id, previous, agentId, now));

        return Result.Ok();
    }

    private void Raise(string topic, string eventType, object payload) =>
        _pending.Add(new PendingEvent(topic, eventType, payload));
}
