using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.IntegrationEngine.Domain;

public enum HandoverStatus : byte
{
    Pending = 1,
    Sent = 2,
    Acknowledged = 3,
    Failed = 4,
}

/// <summary>
/// One CSG handover. The row is the idempotency key: a replayed command finds the existing handover
/// and never creates a second CSG record for the same case.
/// </summary>
public sealed class CsgHandover
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; private set; }

    public string ReferenceNumber { get; private set; } = string.Empty;

    public CaseReportOutcome Outcome { get; private set; }

    public HandoverStatus Status { get; private set; } = HandoverStatus.Pending;

    public int Attempts { get; private set; }

    public string? ExternalId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public string? LastError { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CsgHandover Create(
        Guid caseId,
        string referenceNumber,
        CaseReportOutcome outcome,
        DateTimeOffset now) => new()
        {
            CaseId = caseId,
            ReferenceNumber = referenceNumber,
            Outcome = outcome,
            Status = HandoverStatus.Pending,
            CreatedAt = now,
        };

    public void MarkSent(string? externalId, DateTimeOffset now)
    {
        Attempts++;
        Status = HandoverStatus.Sent;
        ExternalId = externalId;
        SentAt = now;
        LastError = null;
    }

    public void MarkAcknowledged(string? externalId, DateTimeOffset now)
    {
        Status = HandoverStatus.Acknowledged;
        ExternalId = externalId ?? ExternalId;
        AcknowledgedAt = now;
        LastError = null;
    }

    public void MarkFailed(string error, DateTimeOffset now)
    {
        Attempts++;
        Status = HandoverStatus.Failed;
        LastError = error.Length > 2000 ? error[..2000] : error;
    }

    public bool CanRetry => Status is HandoverStatus.Failed or HandoverStatus.Pending;
}
