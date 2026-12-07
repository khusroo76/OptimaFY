using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>A candidate account manager: who they are and how many clients they already own.</summary>
public sealed record KamResponse(
    Guid AgentId,
    string EmployeeCode,
    string FullName,
    string Email,
    int AssignedClients,
    bool IsActive);

/// <summary>
/// The key account manager lookup. It exists so the client create/edit form never asks an operator to
/// type a GUID: the form picks from this list, and the write path re-validates the same rules.
/// <para>
/// "Eligible" means an active agent holding the <c>key_account_manager</c> role. The role is the
/// authority, not a separate flag, because the role is what the access token carries and therefore
/// what the case engine resolves the actor from.
/// </para>
/// </summary>
public sealed class KamDirectory
{
    private readonly OptimumCoreDbContext _db;

    public KamDirectory(OptimumCoreDbContext db) => _db = db;

    public async Task<PagedResponse<KamResponse>> ListAsync(
        string? search,
        bool includeInactive,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var agents = _db.Agents.AsNoTracking()
            .Where(agent => agent.RolesCsv.Contains(Roles.KeyAccountManager));

        if (!includeInactive)
        {
            agents = agents.Where(agent => agent.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();

            agents = agents.Where(agent =>
                agent.FullName.Contains(term)
                || agent.EmployeeCode.Contains(term)
                || agent.Email.Contains(term));
        }

        var window = await agents
            .OrderBy(agent => agent.FullName)
            .ToPagedResponseAsync(page, cancellationToken);

        var agentIds = window.Items.Select(agent => agent.Id).ToArray();

        var counts = agentIds.Length == 0
            ? new Dictionary<Guid, int>()
            : await _db.Clients.AsNoTracking()
                .Where(client => client.KamAgentId != null
                    && agentIds.Contains(client.KamAgentId.Value)
                    && client.Status == ClientStatus.Active)
                .GroupBy(client => client.KamAgentId!.Value)
                .Select(group => new { AgentId = group.Key, Count = group.Count() })
                .ToDictionaryAsync(row => row.AgentId, row => row.Count, cancellationToken);

        return new PagedResponse<KamResponse>(
            window.Items.Select(agent => new KamResponse(
                agent.Id,
                agent.EmployeeCode,
                agent.FullName,
                agent.Email,
                counts.GetValueOrDefault(agent.Id),
                agent.IsActive)).ToArray(),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    /// <summary>
    /// Confirms an agent may own a client. Returns the failure the caller should surface, or null.
    /// Called from the write path so the rule is enforced even if the form is bypassed.
    /// </summary>
    public async Task<AppError?> CheckEligibleAsync(
        Guid? kamAgentId,
        CancellationToken cancellationToken = default)
    {
        if (kamAgentId is not { } agentId)
        {
            return null;
        }

        var agent = await _db.Agents.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == agentId, cancellationToken);

        if (agent is null)
        {
            return AppError.Create(ErrorCodes.KamNotFound, $"User {agentId} does not exist.");
        }

        if (!agent.Roles.Contains(Roles.KeyAccountManager))
        {
            return AppError.Create(ErrorCodes.KamIneligible,
                $"'{agent.EmployeeCode}' does not hold the {Roles.KeyAccountManager} role.");
        }

        return agent.IsActive
            ? null
            : AppError.Create(ErrorCodes.KamInactive, $"'{agent.EmployeeCode}' is deactivated.");
    }
}
