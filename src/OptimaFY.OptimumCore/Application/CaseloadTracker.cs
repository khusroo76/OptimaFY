using Microsoft.EntityFrameworkCore;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

/// <summary>Mirror of the CaseEngine <c>case.assigned</c> / <c>case.reassigned</c> payload.</summary>
public sealed record CaseAssignedEvent(Guid CaseId, string? PreviousAgentId, string AgentId, DateTimeOffset AssignedAt);

/// <summary>Mirror of the CaseEngine <c>case.finalised</c> payload.</summary>
public sealed record CaseClosedEvent(Guid CaseId, string Stage, DateTimeOffset ClosedAt);

/// <summary>Mirror of the CaseEngine <c>case.cancelled</c> payload (client deactivation).</summary>
public sealed record CaseCancelledEvent(Guid CaseId, string Reason, DateTimeOffset CancelledAt);

/// <summary>
/// Keeps <see cref="Agent.OpenCaseload"/> true. The ledger is the authority: an assignment opens a
/// row, a reassignment moves it, a closure closes it, and the agent's counter is recomputed from the
/// open rows. That makes a re-delivered event (or a repair) converge instead of drifting.
/// </summary>
public sealed class CaseloadTracker
{
    private readonly OptimumCoreDbContext _db;

    public CaseloadTracker(OptimumCoreDbContext db) => _db = db;

    public async Task AssignAsync(
        Guid caseId,
        string? previousAgentId,
        string agentId,
        DateTimeOffset assignedAt,
        CancellationToken cancellationToken = default)
    {
        if (caseId == Guid.Empty || string.IsNullOrWhiteSpace(agentId))
        {
            return;
        }

        var entry = await _db.CaseloadEntries
            .FirstOrDefaultAsync(item => item.CaseId == caseId, cancellationToken);

        if (entry is null)
        {
            _db.CaseloadEntries.Add(CaseloadEntry.Open(caseId, agentId, assignedAt));
        }
        else
        {
            entry.Reassign(agentId, assignedAt);
        }

        await _db.SaveChangesAsync(cancellationToken);

        await RecomputeAsync([previousAgentId, agentId], cancellationToken);
    }

    public async Task CloseAsync(
        Guid caseId,
        DateTimeOffset closedAt,
        CancellationToken cancellationToken = default)
    {
        var entry = await _db.CaseloadEntries
            .FirstOrDefaultAsync(item => item.CaseId == caseId, cancellationToken);

        if (entry is null || !entry.IsOpen)
        {
            return;
        }

        entry.Close(closedAt);

        await _db.SaveChangesAsync(cancellationToken);

        await RecomputeAsync([entry.AgentId], cancellationToken);
    }

    /// <summary>Recounts the open rows for the given agent ids and stores the totals on the roster.</summary>
    public async Task RecomputeAsync(
        IEnumerable<string?> agentIds,
        CancellationToken cancellationToken = default)
    {
        var ids = agentIds
            .Where(agentId => !string.IsNullOrWhiteSpace(agentId) && Guid.TryParse(agentId, out _))
            .Select(agentId => Guid.Parse(agentId!))
            .Distinct()
            .ToArray();

        foreach (var id in ids)
        {
            var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

            if (agent is null)
            {
                continue;
            }

            var caseload = await _db.CaseloadEntries
                .CountAsync(entry => entry.AgentId == agent.Id.ToString() && entry.ClosedAt == null, cancellationToken);

            agent.SetOpenCaseload(caseload);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Full recount, used by the startup repair path when the ledger outlived a reset.</summary>
    public async Task RecomputeAllAsync(CancellationToken cancellationToken = default)
    {
        var totals = await _db.CaseloadEntries
            .Where(entry => entry.ClosedAt == null)
            .GroupBy(entry => entry.AgentId)
            .Select(group => new { AgentId = group.Key, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        var agents = await _db.Agents.ToArrayAsync(cancellationToken);

        foreach (var agent in agents)
        {
            var total = totals.FirstOrDefault(row => row.AgentId == agent.Id.ToString());
            agent.SetOpenCaseload(total?.Count ?? 0);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
