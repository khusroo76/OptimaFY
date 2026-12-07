using OptimaFY.Core.Security;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// An application role: a named bundle of <see cref="Permission"/> codes. The slug is the value the
/// access token carries, so it maps one-to-one onto <c>CaseActor</c> (see
/// <see cref="CaseActorRoles"/>). System roles cannot be deleted; their bundles stay editable except
/// for <c>admin</c>, which always holds every permission.
/// </summary>
public sealed class Role
{
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public bool IsSystem { get; private set; } = true;

    public static Role Define(string code, string name, string description, bool isSystem = false) => new()
    {
        Code = code,
        Name = name.Trim(),
        Description = description.Trim(),
        IsSystem = isSystem,
    };

    public void Update(string name, string description)
    {
        Name = name.Trim();
        Description = description.Trim();
    }
}

/// <summary>A capability an endpoint can require; see <see cref="Permissions"/> for the codes.</summary>
public sealed class Permission
{
    public string Code { get; private set; } = string.Empty;

    /// <summary>Module the permission belongs to (users, roles, org, audit).</summary>
    public string Area { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;
}

/// <summary>Role-to-permission grant. Primary key is the pair; there are no duplicate grants.</summary>
public sealed class RolePermission
{
    public string RoleCode { get; private set; } = string.Empty;

    public string PermissionCode { get; private set; } = string.Empty;

    public static RolePermission Grant(string roleCode, string permissionCode) => new()
    {
        RoleCode = roleCode,
        PermissionCode = permissionCode,
    };
}

/// <summary>
/// A role held by a user. <see cref="Agent.RolesCsv"/> remains the denormalised copy the token and
/// the assignment query read; this table is the authoritative record an audit can be reconciled
/// against.
/// </summary>
public sealed class UserRole
{
    public Guid AgentId { get; private set; }

    public string RoleCode { get; private set; } = string.Empty;

    public static UserRole Grant(Guid agentId, string roleCode) => new() { AgentId = agentId, RoleCode = roleCode };
}

/// <summary>
/// The catalogue seeded into the database (<c>HasData</c>): the seven role slugs and the permission
/// bundles the BRD permission matrix resolves to today. Widening a bundle is a migration, which is
/// the point - grants are reviewed like schema.
/// </summary>
public static class AccessCatalog
{
    public static readonly (string Code, string Area, string Description)[] PermissionDefinitions =
    [
        (Permissions.UsersRead, "users", "Read the staff roster, its memberships and its audit trail."),
        (Permissions.UsersWrite, "users", "Register and update staff members and their memberships."),
        (Permissions.UsersDeactivate, "users", "Deactivate a staff member."),
        (Permissions.RolesRead, "roles", "Read roles and their permission bundles."),
        (Permissions.RolesWrite, "roles", "Create roles and change permission bundles."),
        (Permissions.OrgRead, "org", "Read the organisation hierarchy."),
        (Permissions.OrgWrite, "org", "Create, rename, move, (de)activate organisation units and set leaders."),
        (Permissions.AuditRead, "audit", "Read the user, role and organisation audit trail."),
        (Permissions.ClientsRead, "clients", "Read the client master, its workflow binding and its check definitions."),
        (Permissions.ClientsWrite, "clients", "Register and update clients."),
        (Permissions.ClientsDeactivate, "clients", "Deactivate a client."),
        (Permissions.ClientsKam, "clients", "Change a client's key account manager and read the KAM lookup."),
        (Permissions.ClientsCaseflow, "clients", "Bind a client to a published workflow and migrate it to another version."),
        (Permissions.WorkflowsRead, "workflows", "Read the global workflow design catalogue."),
        (Permissions.WorkflowsWrite, "workflows", "Author and publish global workflow definition versions."),
        (Permissions.ChecksRead, "checks", "Read the global check definition catalogue and client check copies."),
        (Permissions.ChecksWrite, "checks", "Author and publish global check definition versions, and validate check data."),
    ];

    public static readonly (string Code, string Name, string Description)[] RoleDefinitions =
    [
        (Roles.Applicant, "Applicant", "IMS applicant: submits cases and corrections. Has no platform permission."),
        (Roles.ValidationAgent, "Validation Agent", "Validates and finalises assigned cases."),
        (Roles.ImtAgent, "IMT Agent", "Executes verification work and QA review."),
        (Roles.TeamLeader, "Team Leader", "Runs a team: manages its members and org data."),
        (Roles.KeyAccountManager, "Key Account Manager",
            "Read-only client owner: sees the cases of the clients it is assigned to and nothing else."),
        (Roles.Integration, "Integration", "Machine credential for client-facing egress."),
        (Roles.Admin, "Administrator", "Platform administration: holds every permission."),
        (Roles.Internal, "Internal Service", "Machine credential for service-to-service calls."),
    ];

    /// <summary>Grants for the seeded roles. Roles absent from this table hold no permission.</summary>
    public static readonly (string RoleCode, string[] Permissions)[] Grants =
    [
        (Roles.Admin, Permissions.All),
        (Roles.TeamLeader, [Permissions.UsersRead, Permissions.UsersWrite, Permissions.RolesRead,
            Permissions.OrgRead, Permissions.OrgWrite, Permissions.AuditRead]),
        (Roles.ValidationAgent, [Permissions.UsersRead, Permissions.OrgRead]),
        (Roles.ImtAgent, [Permissions.UsersRead, Permissions.OrgRead]),

        // The KAM is read-only by design. `workflows.read`/`checks.read` let the dashboard describe
        // what a client is configured with; no write grant and no case transition is given.
        (Roles.KeyAccountManager, [Permissions.ClientsRead, Permissions.WorkflowsRead, Permissions.ChecksRead]),
        (Roles.Applicant, []),
        (Roles.Integration, []),
        (Roles.Internal, []),
    ];

    /// <summary>Role codes that may not be deleted and whose grants are fixed.</summary>
    public static readonly string[] ImmutableRoles = [Roles.Admin, Roles.Internal];

    public static bool IsImmutable(string roleCode) =>
        ImmutableRoles.Contains(roleCode, StringComparer.OrdinalIgnoreCase);

    public static string[] PermissionsFor(string roleCode) =>
        Grants.FirstOrDefault(grant => string.Equals(grant.RoleCode, roleCode, StringComparison.OrdinalIgnoreCase))
            .Permissions ?? [];
}
