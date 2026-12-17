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
        (Permissions.OrgCalendarWrite, "org", "Set an office's country, city, working week, working day and GMT offset."),
        (Permissions.TeamsRead, "teams", "Read who belongs to a team, in what hierarchy role and reporting to whom."),
        (Permissions.TeamsWrite, "teams", "Place staff in teams, set their hierarchy role and their reporting line."),
        (Permissions.AuditRead, "audit", "Read the user, role and organisation audit trail."),
        (Permissions.ProsRead, "pros", "Read the external PRO register."),
        (Permissions.ProsWrite, "pros", "Register a PRO and activate or deactivate one."),
        (Permissions.CorporatesRead, "corporates", "Read corporates, their member users, their wallets and the demo-request list."),
        (Permissions.CorporatesWrite, "corporates", "Register, edit and deactivate a corporate and manage its member users."),
        (Permissions.CorporatesReview, "corporates", "Decide a corporate's review: status, payment method and remarks."),
        (Permissions.CorporatesWallet, "corporates", "Record a manual wallet top-up for a corporate."),
        (Permissions.ClientsRead, "clients", "Read the client master, its workflow binding and its check definitions."),
        (Permissions.ClientsWrite, "clients", "Register and update clients."),
        (Permissions.ClientsDeactivate, "clients", "Deactivate a client."),
        (Permissions.ClientsKam, "clients", "Change a client's key account manager and read the KAM lookup."),
        (Permissions.ClientsCaseflow, "clients", "Bind a client to a published workflow and migrate it to another version."),
        (Permissions.ClientsTat, "clients", "Maintain a client's TAT agreement: targets, units, working week, bands, pause stages and the follow-up plan."),
        (Permissions.WorkflowsRead, "workflows", "Read the global workflow design catalogue."),
        (Permissions.WorkflowsWrite, "workflows", "Author and publish global workflow definition versions."),
        (Permissions.ChecksRead, "checks", "Read the global check definition catalogue and client check copies."),
        (Permissions.ChecksWrite, "checks", "Author and publish global check definition versions, and validate check data."),
        (Permissions.ClientsOnboardingSubmit, "clients", "Submit a client configuration for review, and resubmit after a rejection."),
        (Permissions.ClientsReview, "clients", "Approve or reject a submitted client configuration and read the review screen."),
        (Permissions.ClientsPublish, "clients", "Publish an approved client configuration, making it eligible for cases."),
        (Permissions.PackagesWrite, "packages", "Author, revise and retire the packages a client offers, and their member checks."),
        (Permissions.PricesWrite, "packages", "Maintain a package's prices, one per currency it is offered in."),
        (Permissions.PersonalDataWrite, "personaldata", "Maintain the personal-data fields pinned to a case, per client version."),
        (Permissions.LookupsRead, "lookups", "Read the country and currency masters and the workflow/check pickers."),
        (Permissions.LookupsWrite, "lookups", "Maintain the country and currency masters, including a currency's precision."),
        (Permissions.ClientsReportsRead, "clients", "Read the onboarding dashboard counters and the publication overview."),
        (Permissions.ClientAuditRead, "clients", "Read the client onboarding audit trail."),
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
        (Roles.Pro, "PRO", "External PRO: signs in with a PRO code, holds no platform permission and owns no caseload."),
        (Roles.Finance, "Finance", "Reviews a corporate's payment method and records wallet top-ups."),
    ];

    /// <summary>Grants for the seeded roles. Roles absent from this table hold no permission.</summary>
    public static readonly (string RoleCode, string[] Permissions)[] Grants =
    [
        (Roles.Admin, Permissions.All),
        (Roles.TeamLeader, [Permissions.UsersRead, Permissions.UsersWrite, Permissions.RolesRead,
            Permissions.OrgRead, Permissions.OrgWrite, Permissions.AuditRead,
            // A team leader seats its staff in teams and, when it also runs an office slot, keeps that
            // office's calendar current. Granting the calendar separately keeps the HR-heavy and the
            // timezone-heavy edits apart.
            Permissions.TeamsRead, Permissions.TeamsWrite, Permissions.OrgCalendarWrite,
            // A team leader supervises onboarding: it can read the client master and the dashboards and
            // open a review without becoming the author of the record.
            Permissions.ClientsRead, Permissions.ClientsReview, Permissions.ClientsReportsRead,
            Permissions.ClientAuditRead, Permissions.LookupsRead, Permissions.WorkflowsRead,
            Permissions.ChecksRead, Permissions.CorporatesRead]),
        (Roles.ValidationAgent, [Permissions.UsersRead, Permissions.OrgRead, Permissions.LookupsRead,
            Permissions.ClientsRead]),
        (Roles.ImtAgent, [Permissions.UsersRead, Permissions.OrgRead, Permissions.LookupsRead,
            Permissions.ClientsRead]),

        // D-KAM: the key account manager is the author of its clients' onboarding record. It creates
        // and edits the client, binds the workflow, adopts or authors checks, offers packages and
        // prices them, submits the record for review, decides the review and publishes it. What it may
        // *not* do is move a client between owners (`clients.kam`) or deactivate it (`clients.deactivate`),
        // and it never reaches the global design catalogues (`workflows.write`/`checks.write` stay with
        // the team leader and the administrator): authoring executable logic is a different job from
        // describing a client.
        (Roles.KeyAccountManager,
        [
            Permissions.ClientsRead, Permissions.ClientsWrite, Permissions.ClientsCaseflow,
            Permissions.ClientsTat,
            Permissions.ClientsOnboardingSubmit, Permissions.ClientsReview, Permissions.ClientsPublish,
            Permissions.WorkflowsRead, Permissions.ChecksRead,
            Permissions.PackagesWrite, Permissions.PricesWrite, Permissions.PersonalDataWrite,
            Permissions.LookupsRead, Permissions.ClientsReportsRead, Permissions.ClientAuditRead,
            // The KAM is the corporate's account owner: it reads and edits the profile and its users, and
            // opens the review - Finance records the payment method and the wallet (Q21).
            Permissions.CorporatesRead, Permissions.CorporatesWrite, Permissions.CorporatesReview,
        ]),

        // Q21: Finance reviews the corporate's payment method and records top-ups. It reads clients only so
        // the review screen can show which client a case would be pinned to, and holds no wallet write on
        // any client record.
        (Roles.Finance,
        [
            Permissions.CorporatesRead, Permissions.CorporatesReview, Permissions.CorporatesWallet,
            Permissions.ClientsRead, Permissions.LookupsRead,
        ]),
        (Roles.Applicant, []),
        (Roles.Pro, []),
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
