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

    // Roadmap item 19, slice 5: a case submitted through the corporate portal carries who submitted it, so
    // the IMS list can print "SUBMITTED BY" and a corporate can find its own cases. All three stay null
    // for an applicant's own submission.
    public Guid? SubmittedByCorporateId { get; private set; }

    public string? SubmittedByUserId { get; private set; }

    public string? SubmittedByUserName { get; private set; }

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

    /// <summary>
    /// The configuration this case runs under. Captured at activation and immutable afterwards, so a
    /// client migrating to a newer definition only changes what its <em>next</em> case starts under.
    /// </summary>
    public string? ConfigurationDefinitionId { get; private set; }

    public int? ConfigurationVersion { get; private set; }

    public string? ConfigurationFingerprint { get; private set; }

    /// <summary>The full <see cref="CaseConfigurationSnapshot"/> as JSON: definition, version and checks.</summary>
    public string? ConfigurationJson { get; private set; }

    public DateTimeOffset? ConfigurationPinnedAt { get; private set; }

    /// <summary>Why a case was cancelled (client deactivation). Null on every other path to a terminal stage.</summary>
    public string? CancelledReason { get; private set; }

    /// <summary>The pinned configuration, deserialised. Null while the case has not started.</summary>
    public CaseConfigurationSnapshot? Configuration => CaseConfigurationSnapshot.FromJson(ConfigurationJson);

    public bool IsConfigurationPinned => ConfigurationPinnedAt is not null;

    /// <summary>Optimistic concurrency token; two agents cannot decide the same case twice.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public ICollection<CaseCheck> Checks { get; private set; } = [];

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
        string? applicantPhone = null,
        Guid? submittedByCorporateId = null,
        string? submittedByUserId = null,
        string? submittedByUserName = null)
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
            SubmittedByCorporateId = submittedByCorporateId,
            SubmittedByUserId = string.IsNullOrWhiteSpace(submittedByUserId) ? null : submittedByUserId.Trim(),
            SubmittedByUserName = string.IsNullOrWhiteSpace(submittedByUserName)
                ? null
                : submittedByUserName.Trim(),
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

/// <summary>
/// Configuration pinning lives beside the aggregate so nothing outside it can rewrite what a running
/// case started under. A second pin is ignored: a redelivered activation cannot move a case.
/// </summary>
public sealed partial class CaseFile
{
    public void PinConfiguration(CaseConfigurationSnapshot configuration, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (IsConfigurationPinned)
        {
            return;
        }

        ConfigurationDefinitionId = configuration.DefinitionId;
        ConfigurationVersion = configuration.DefinitionVersion;
        ConfigurationFingerprint = configuration.DefinitionFingerprint;
        ConfigurationJson = configuration.ToJson();
        ConfigurationPinnedAt = now;
    }

    /// <summary>
    /// The checks this case dispatches: the checks the client's configuration pinned at activation. A case
    /// that could not be pinned (no client, or no configuration on it) runs the platform's own three checks,
    /// which is what every case ran before pinning existed. The list is a set of check codes, so a
    /// configuration may dispatch one check or many, and families never limit it.
    /// </summary>
    public IReadOnlyList<CheckPlan> ChecksToRun
    {
        get
        {
            var pinned = Configuration?.CheckPlans ?? [];

            return pinned.Count > 0 ? pinned : PlatformCheckCatalog.Defaults;
        }
    }
}