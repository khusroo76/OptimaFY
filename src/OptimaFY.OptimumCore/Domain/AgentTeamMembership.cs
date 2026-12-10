namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The hierarchy role a staff member holds <em>inside one team</em> — Manager, Team Lead, Agent. It is a
/// closed catalogue on purpose and is deliberately kept off <see cref="Agent.RolesCsv"/>: that list is
/// the permission axis and maps onto <c>CaseActor</c>, where an unknown slug falls through to the
/// highest-privilege actor. A hierarchy role must never be able to become a permission by accident.
/// </summary>
public static class TeamRoles
{
    public const string Manager = "manager";
    public const string TeamLead = "team_lead";
    public const string SeniorAgent = "senior_agent";
    public const string Agent = "agent";

    public static readonly (string Code, string Name)[] All =
    [
        (Manager, "Manager"),
        (TeamLead, "Team Lead"),
        (SeniorAgent, "Senior Agent"),
        (Agent, "Agent"),
    ];

    /// <summary>Most senior first: a member holding several rows reports at the highest rank they hold.</summary>
    public static readonly string[] Ranked = [Manager, TeamLead, SeniorAgent, Agent];

    public static bool IsDefined(string? code) =>
        code is not null && All.Any(role => string.Equals(role.Code, code, StringComparison.OrdinalIgnoreCase));

    public static string Normalise(string? code) =>
        (code ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>The highest rank in a set of roles, or null when the set is empty.</summary>
    public static string? Highest(IEnumerable<string> codes) =>
        Ranked.FirstOrDefault(rank => codes.Contains(rank, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// One row of "this staff member works in this team": the many-to-many side of the organisation that the
/// tree cannot express. A staff member sits in exactly one <see cref="OrgUnitLevel.Unit"/> (their office
/// and therefore their calendar) but belongs to 1..N teams, and may hold a different hierarchy role in
/// each — Manager of Data Entry while working as an Agent in Validation.
/// </summary>
public sealed class AgentTeamMembership
{
    public Guid AgentId { get; private set; }

    /// <summary>Always a <see cref="OrgUnitLevel.Team"/> node; enforced by <c>TeamAdmin</c>.</summary>
    public Guid TeamOrgUnitId { get; private set; }

    public string TeamRole { get; private set; } = TeamRoles.Agent;

    /// <summary>
    /// The person this member reports to <em>within this team</em>. Null means "reports outside the team"
    /// (to the unit leader); a cycle is refused by <c>TeamAdmin</c>.
    /// </summary>
    public Guid? ReportsToAgentId { get; private set; }

    /// <summary>At most one row per member is primary: the team a roster list should show first.</summary>
    public bool IsPrimary { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static AgentTeamMembership Grant(
        Guid agentId,
        Guid teamOrgUnitId,
        string teamRole,
        Guid? reportsToAgentId,
        bool isPrimary,
        DateTimeOffset now) => new()
        {
            AgentId = agentId,
            TeamOrgUnitId = teamOrgUnitId,
            TeamRole = TeamRoles.Normalise(teamRole),
            ReportsToAgentId = reportsToAgentId,
            IsPrimary = isPrimary,
            CreatedAt = now,
        };

    public void Revise(string teamRole, Guid? reportsToAgentId, bool isPrimary)
    {
        TeamRole = TeamRoles.Normalise(teamRole);
        ReportsToAgentId = reportsToAgentId;
        IsPrimary = isPrimary;
    }
}
