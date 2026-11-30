namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// One case's contribution to an agent's caseload. OptimumCore has no case table, so the assignment
/// events it consumes are denormalised into this ledger: the open rows are the caseload, and a
/// re-delivered event is harmless because the case id is the key.
/// </summary>
public sealed class CaseloadEntry
{
    public Guid CaseId { get; private set; }

    /// <summary>Agent id as it appears on the event; case events carry it as a string.</summary>
    public string AgentId { get; private set; } = string.Empty;

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public bool IsOpen => ClosedAt is null;

    public static CaseloadEntry Open(Guid caseId, string agentId, DateTimeOffset now) => new()
    {
        CaseId = caseId,
        AgentId = agentId,
        OpenedAt = now,
    };

    public void Reassign(string agentId, DateTimeOffset now)
    {
        AgentId = agentId;
        OpenedAt = now;
        ClosedAt = null;
    }

    public void Close(DateTimeOffset now) => ClosedAt ??= now;
}
