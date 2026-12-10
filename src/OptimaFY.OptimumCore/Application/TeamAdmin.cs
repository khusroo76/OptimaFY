using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

/// <summary>A hierarchy role as a picker shows it.</summary>
public sealed record TeamRoleOption(string Code, string Name);

/// <summary>
/// A team with the office context a screen needs: which department it sits in, which office's calendar
/// governs it and how many people are in it.
/// </summary>
public sealed record TeamSummary(
    Guid TeamId,
    string Code,
    string Name,
    bool IsActive,
    Guid? UnitId,
    string? UnitCode,
    string? UnitName,
    string? DepartmentCode,
    string? DepartmentName,
    string? CountryCode,
    string? CityName,
    IReadOnlyList<string> WorkingDays,
    TimeOnly? WorkdayStart,
    TimeOnly? WorkdayEnd,
    int? GmtOffsetMinutes,
    Guid? LeaderAgentId,
    int MemberCount);

/// <summary>One row of "who is in this team, in what role, reporting to whom".</summary>
public sealed record TeamMember(
    Guid TeamId,
    string TeamCode,
    string TeamName,
    string TeamRole,
    Guid AgentId,
    string EmployeeCode,
    string FullName,
    string Email,
    bool IsActive,
    Guid? ReportsToAgentId,
    string? ReportsToName,
    bool IsPrimary,
    DateTimeOffset JoinedAt);

/// <summary>One team a staff member joins. <c>TeamRole</c> is the hierarchy role inside that team.</summary>
public sealed record TeamAssignment(
    Guid TeamId,
    string TeamRole,
    Guid? ReportsToAgentId = null,
    bool IsPrimary = false);

/// <summary>Replace-all body: the set sent is the set the staff member holds afterwards.</summary>
public sealed record SetTeamsRequest(IReadOnlyList<TeamAssignment>? Teams);

/// <summary>
/// Owns the second axis of the organisation: the tree says where someone <em>sits</em> (one Unit), this
/// says which teams they <em>work in</em> (1..N), in what hierarchy role, reporting to whom. The two are
/// deliberately separate — a person has one office and one calendar but several working groups.
/// </summary>
public sealed class TeamAdmin
{
    /// <summary>The closed hierarchy-role catalogue. Never merged into the permission roles.</summary>
    public static readonly IReadOnlyList<TeamRoleOption> Roles =
        TeamRoles.All.Select(role => new TeamRoleOption(role.Code, role.Name)).ToArray();

    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly OrgUnitService _org;

    public TeamAdmin(OptimumCoreDbContext db, ISystemClock clock, UserAuditLog audit, OrgUnitService org)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _org = org;
    }

    /// <summary>
    /// U6'/H14-H16. Replace-all, so a caller states the whole set and the service derives the difference.
    /// Refusals, in the order they matter: the person must be active staff of an office; at least one
    /// team; each team must be an active Team node inside the person's own office; each role must be a
    /// known hierarchy role; and a reporting edge must point at a colleague in that same team, never at
    /// themselves and never in a cycle.
    /// </summary>
    public async Task<Result<IReadOnlyList<TeamMember>>> SetTeamsAsync(
        Guid agentId,
        IReadOnlyList<TeamAssignment>? teams,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == agentId, cancellationToken);

        if (agent is null)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.UserNotFound,
                $"User {agentId} does not exist.");
        }

        if (!agent.IsActive)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.AccountInactive,
                $"'{agent.EmployeeCode}' is deactivated; reactivate the account before placing it in a team.");
        }

        var wanted = teams ?? [];

        if (wanted.Count == 0)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamMembershipRequired,
                "A staff member must belong to at least one team. To take someone off every team, deactivate the account.");
        }

        if (wanted.Select(assignment => assignment.TeamId).Distinct().Count() != wanted.Count)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(AppError.Validation(
                "teams", "A team can be listed only once."));
        }

        if (wanted.Count(assignment => assignment.IsPrimary) > 1)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(AppError.Validation(
                "teams", "Only one team can be primary."));
        }

        var seat = await _db.OrgUnits.AsNoTracking()
            .FirstOrDefaultAsync(unit => unit.Id == agent.OrgUnitId, cancellationToken);

        if (seat is null)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamNotInAgentUnit,
                $"'{agent.EmployeeCode}' is not seated in an organisation unit yet.");
        }

        var seatUnit = await _org.ResolveUnitAsync(seat.Id, cancellationToken);

        if (seatUnit is null)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamNotInAgentUnit,
                $"'{seat.Code}' is not inside an office, so it has no teams to join.");
        }

        var validated = new List<(TeamAssignment Assignment, OrgUnit Team)>(wanted.Count);

        foreach (var assignment in wanted)
        {
            var team = await _db.OrgUnits.AsNoTracking()
                .FirstOrDefaultAsync(unit => unit.Id == assignment.TeamId, cancellationToken);

            if (team is null)
            {
                return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.OrgUnitNotFound,
                    $"Team {assignment.TeamId} does not exist.");
            }

            if (team.Level != OrgUnitLevel.Team)
            {
                return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.OrgUnitLevelInvalid,
                    $"'{team.Code}' is a {team.Level}; only a Team can be joined.");
            }

            if (!team.IsActive)
            {
                return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.OrgUnitInactive,
                    $"Team '{team.Code}' is deactivated.");
            }

            var teamUnit = await _org.ResolveUnitAsync(team.Id, cancellationToken);

            if (teamUnit is null || teamUnit.Id != seatUnit.Id)
            {
                return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamNotInAgentUnit,
                    $"Team '{team.Code}' belongs to {teamUnit?.Code ?? "another office"}; " +
                    $"'{agent.EmployeeCode}' sits in '{seatUnit.Code}'.");
            }

            if (!TeamRoles.IsDefined(assignment.TeamRole))
            {
                return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamRoleInvalid,
                    $"'{assignment.TeamRole}' is not a hierarchy role; use one of " +
                    $"{string.Join(", ", TeamRoles.Ranked)}.");
            }

            var reportsTo = assignment.ReportsToAgentId;

            if (reportsTo is not null)
            {
                if (reportsTo == agent.Id)
                {
                    return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamReportsToInvalid,
                        $"'{agent.EmployeeCode}' cannot report to themselves.");
                }

                var sameTeam = await _db.TeamMemberships.AsNoTracking()
                    .AnyAsync(row => row.TeamOrgUnitId == team.Id && row.AgentId == reportsTo, cancellationToken);

                if (!sameTeam)
                {
                    return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamReportsToInvalid,
                        $"The reporting line in '{team.Code}' must point at a member of that team.");
                }

                if (await ReportsUpToAsync(team.Id, reportsTo.Value, agent.Id, cancellationToken))
                {
                    return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.TeamCycle,
                        $"That reporting line would make '{team.Code}' cyclic.");
                }
            }

            validated.Add((assignment, team));
        }

        var existing = await _db.TeamMemberships
            .Where(row => row.AgentId == agent.Id)
            .ToArrayAsync(cancellationToken);

        _db.TeamMemberships.RemoveRange(existing);

        // A roster list needs a first row; when the caller names none, the first team becomes primary.
        var primaryAssigned = validated.Any(entry => entry.Assignment.IsPrimary);

        for (var index = 0; index < validated.Count; index++)
        {
            var (assignment, team) = validated[index];

            _db.TeamMemberships.Add(AgentTeamMembership.Grant(
                agent.Id,
                team.Id,
                assignment.TeamRole,
                assignment.ReportsToAgentId,
                assignment.IsPrimary || (!primaryAssigned && index == 0),
                _clock.UtcNow));
        }

        _audit.Record(UserAuditActions.UserTeamsChanged, AuditEntityTypes.TeamMembership, agent.Id,
            $"{agent.EmployeeCode} now works in " +
            $"{string.Join(", ", validated.Select(entry => $"{entry.Team.Code} ({entry.Assignment.TeamRole})"))}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<IReadOnlyList<TeamMember>>.Ok(await TeamsOfAsync(agent.Id, cancellationToken));
    }

    /// <summary>Every team the staff member belongs to: what the roster row shows.</summary>
    public async Task<IReadOnlyList<TeamMember>> TeamsOfAsync(
        Guid agentId,
        CancellationToken cancellationToken = default) =>
        await BuildAsync(row => row.AgentId == agentId, cancellationToken);

    /// <summary>
    /// The same rows for a whole page of staff, in four queries: the roster list needs every person's
    /// teams at once, and one call per row would be one call per row.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<TeamMember>>> TeamsOfAsync(
        IReadOnlyList<Guid> agentIds,
        CancellationToken cancellationToken = default)
    {
        if (agentIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<TeamMember>>();
        }

        var rows = await BuildAsync(row => agentIds.Contains(row.AgentId), cancellationToken);

        return rows
            .GroupBy(row => row.AgentId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<TeamMember>)group.ToArray());
    }

    /// <summary>The team's roster, managers and leads included.</summary>
    public async Task<Result<IReadOnlyList<TeamMember>>> MembersAsync(
        Guid teamId,
        CancellationToken cancellationToken = default)
    {
        var team = await _db.OrgUnits.AsNoTracking()
            .FirstOrDefaultAsync(unit => unit.Id == teamId, cancellationToken);

        if (team is null)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Team {teamId} does not exist.");
        }

        if (team.Level != OrgUnitLevel.Team)
        {
            return Result<IReadOnlyList<TeamMember>>.Fail(ErrorCodes.OrgUnitLevelInvalid,
                $"'{team.Code}' is a {team.Level}, not a Team.");
        }

        return Result<IReadOnlyList<TeamMember>>.Ok(
            await BuildAsync(row => row.TeamOrgUnitId == teamId, cancellationToken));
    }

    /// <summary>
    /// The team list behind "who works in Data Entry in the UAE office". <paramref name="unitId"/> and
    /// <paramref name="departmentId"/> narrow the tree; passing neither means every team.
    /// </summary>
    public async Task<Result<IReadOnlyList<TeamSummary>>> ListAsync(
        Guid? unitId,
        Guid? departmentId,
        string? search,
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        var query = _db.OrgUnits.AsNoTracking().Where(unit => unit.Level == OrgUnitLevel.Team);

        if (!includeInactive)
        {
            query = query.Where(unit => unit.IsActive);
        }

        if (unitId is not null)
        {
            query = query.Where(unit => unit.ParentId == unitId);
        }

        if (departmentId is not null)
        {
            var officeIds = await _db.OrgUnits.AsNoTracking()
                .Where(unit => unit.ParentId == departmentId)
                .Select(unit => unit.Id)
                .ToArrayAsync(cancellationToken);

            if (officeIds.Length == 0)
            {
                var exists = await _db.OrgUnits
                    .AnyAsync(unit => unit.Id == departmentId, cancellationToken);

                if (!exists)
                {
                    return Result<IReadOnlyList<TeamSummary>>.Fail(ErrorCodes.OrgUnitNotFound,
                        $"Department {departmentId} does not exist.");
                }
            }

            query = query.Where(unit => unit.ParentId != null && officeIds.Contains(unit.ParentId.Value));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();

            query = query.Where(unit => unit.Code.ToLower().Contains(term) || unit.Name.ToLower().Contains(term));
        }

        var teams = await query.OrderBy(unit => unit.Path).ToArrayAsync(cancellationToken);

        if (teams.Length == 0)
        {
            return Result<IReadOnlyList<TeamSummary>>.Ok([]);
        }

        var teamIds = teams.Select(team => team.Id).ToArray();

        var counts = await _db.TeamMemberships.AsNoTracking()
            .Where(row => teamIds.Contains(row.TeamOrgUnitId))
            .GroupBy(row => row.TeamOrgUnitId)
            .Select(group => new { TeamId = group.Key, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        var countByTeam = counts.ToDictionary(row => row.TeamId, row => row.Count);

        var officeIdsForTeams = teams
            .Where(team => team.ParentId is not null)
            .Select(team => team.ParentId!.Value)
            .Distinct()
            .ToArray();

        var offices = await _db.OrgUnits.AsNoTracking()
            .Where(unit => officeIdsForTeams.Contains(unit.Id))
            .ToArrayAsync(cancellationToken);

        var officeById = offices.ToDictionary(unit => unit.Id);

        var departmentIds = offices
            .Where(office => office.ParentId is not null)
            .Select(office => office.ParentId!.Value)
            .Distinct()
            .ToArray();

        var departments = await _db.OrgUnits.AsNoTracking()
            .Where(unit => departmentIds.Contains(unit.Id))
            .ToArrayAsync(cancellationToken);

        var departmentById = departments.ToDictionary(unit => unit.Id);

        return Result<IReadOnlyList<TeamSummary>>.Ok(teams.Select(team =>
        {
            var office = team.ParentId is not null && officeById.TryGetValue(team.ParentId.Value, out var foundOffice)
                ? foundOffice
                : null;

            var department = office?.ParentId is not null
                && departmentById.TryGetValue(office.ParentId.Value, out var foundDepartment)
                    ? foundDepartment
                    : null;

            return new TeamSummary(
                team.Id,
                team.Code,
                team.Name,
                team.IsActive,
                office?.Id,
                office?.Code,
                office?.Name,
                department?.Code,
                department?.Name,
                office?.CountryCode,
                office?.CityName,
                SplitDays(office?.WorkingDaysCsv),
                office?.WorkdayStartTime,
                office?.WorkdayEndTime,
                office?.GmtOffsetMinutes,
                team.LeaderAgentId,
                countByTeam.GetValueOrDefault(team.Id));
        }).ToArray());
    }

    /// <summary>The role catalogue, so the SPA never hard-codes manager/team_lead/agent.</summary>
    public IReadOnlyList<TeamRoleOption> RoleOptions() => Roles;

    /// <summary>
    /// Walks the reporting chain upwards from <paramref name="from"/> inside one team looking for
    /// <paramref name="target"/>. A visited set bounds the walk even if the data already contains a cycle.
    /// </summary>
    private async Task<bool> ReportsUpToAsync(
        Guid teamId,
        Guid from,
        Guid target,
        CancellationToken cancellationToken)
    {
        var edges = await _db.TeamMemberships.AsNoTracking()
            .Where(row => row.TeamOrgUnitId == teamId)
            .Select(row => new { row.AgentId, row.ReportsToAgentId })
            .ToArrayAsync(cancellationToken);

        var reportsTo = edges.ToDictionary(row => row.AgentId, row => row.ReportsToAgentId);

        var visited = new HashSet<Guid>();
        var current = from;

        while (visited.Add(current))
        {
            if (current == target)
            {
                return true;
            }

            if (!reportsTo.TryGetValue(current, out var next) || next is null)
            {
                return false;
            }

            current = next.Value;
        }

        return true;
    }

    private async Task<IReadOnlyList<TeamMember>> BuildAsync(
        System.Linq.Expressions.Expression<Func<AgentTeamMembership, bool>> filter,
        CancellationToken cancellationToken)
    {
        var rows = await _db.TeamMemberships.AsNoTracking()
            .Where(filter)
            .ToArrayAsync(cancellationToken);

        if (rows.Length == 0)
        {
            return [];
        }

        var agentIds = rows.Select(row => row.AgentId).ToArray();
        var teamIds = rows.Select(row => row.TeamOrgUnitId).Distinct().ToArray();

        var agents = await _db.Agents.AsNoTracking()
            .Where(agent => agentIds.Contains(agent.Id))
            .ToArrayAsync(cancellationToken);

        var teams = await _db.OrgUnits.AsNoTracking()
            .Where(unit => teamIds.Contains(unit.Id))
            .ToArrayAsync(cancellationToken);

        // A reports-to target is often the manager, who is not one of the agents on the page.
        var managerIds = rows
            .Where(row => row.ReportsToAgentId is not null)
            .Select(row => row.ReportsToAgentId!.Value)
            .Distinct()
            .Where(id => !agentIds.Contains(id))
            .ToArray();

        var managers = managerIds.Length == 0
            ? []
            : await _db.Agents.AsNoTracking()
                .Where(agent => managerIds.Contains(agent.Id))
                .ToArrayAsync(cancellationToken);

        var agentById = agents.Concat(managers)
            .GroupBy(agent => agent.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var teamById = teams.ToDictionary(unit => unit.Id);

        return rows
            .Where(row => agentById.ContainsKey(row.AgentId) && teamById.ContainsKey(row.TeamOrgUnitId))
            .Select(row =>
            {
                var agent = agentById[row.AgentId];
                var team = teamById[row.TeamOrgUnitId];

                return new TeamMember(
                    team.Id,
                    team.Code,
                    team.Name,
                    row.TeamRole,
                    agent.Id,
                    agent.EmployeeCode,
                    agent.FullName,
                    agent.Email,
                    agent.IsActive,
                    row.ReportsToAgentId,
                    row.ReportsToAgentId is not null
                        && agentById.TryGetValue(row.ReportsToAgentId.Value, out var manager)
                            ? manager.FullName
                            : null,
                    row.IsPrimary,
                    row.CreatedAt);
            })
            .OrderBy(member => member.TeamName, StringComparer.OrdinalIgnoreCase)

            // Ranked is most-senior-first, so ascending on the index lists a manager above a team lead
            // above an agent - the order a roster is read in.
            .ThenBy(member => Array.IndexOf(TeamRoles.Ranked, member.TeamRole))
            .ThenBy(member => member.EmployeeCode, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> SplitDays(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
