namespace OptimaFY.Core.Security;

/// <summary>
/// Permission codes. A role is a named bundle of these (OptimumCore stores the bundle as data), and
/// the access token carries one <c>permission</c> claim per grant, so every service can authorize on
/// the capability rather than on the role slug. Codes are part of the API contract: add, never rename.
/// </summary>
public static class Permissions
{
    // Staff roster
    public const string UsersRead = "users.read";
    public const string UsersWrite = "users.write";
    public const string UsersDeactivate = "users.deactivate";

    // Role catalogue
    public const string RolesRead = "roles.read";
    public const string RolesWrite = "roles.write";

    // Organisation hierarchy
    public const string OrgRead = "org.read";
    public const string OrgWrite = "org.write";

    // Audit trail
    public const string AuditRead = "audit.read";

    // Client master (OptimumCore, `docs/wiki/13-OptimumCore.md` §C)
    public const string ClientsRead = "clients.read";
    public const string ClientsWrite = "clients.write";
    public const string ClientsDeactivate = "clients.deactivate";

    /// <summary>Moves a client to another key account manager and reads the KAM lookup.</summary>
    public const string ClientsKam = "clients.kam";

    /// <summary>Binds a client to a workflow definition and migrates it to a newer global version.</summary>
    public const string ClientsCaseflow = "clients.caseflow";

    // Global design catalogues. Authoring a workflow is authoring executable logic, so it is kept
    // separate from `clients.caseflow` on purpose: an operator may bind a published definition
    // without being able to publish a new one.
    public const string WorkflowsRead = "workflows.read";
    public const string WorkflowsWrite = "workflows.write";
    public const string ChecksRead = "checks.read";
    public const string ChecksWrite = "checks.write";

    public static readonly string[] All =
    [
        UsersRead, UsersWrite, UsersDeactivate, RolesRead, RolesWrite, OrgRead, OrgWrite, AuditRead,
        ClientsRead, ClientsWrite, ClientsDeactivate, ClientsKam, ClientsCaseflow,
        WorkflowsRead, WorkflowsWrite, ChecksRead, ChecksWrite,
    ];

    /// <summary>Policy name registered for a permission by <see cref="PermissionPolicies"/>.</summary>
    public static string Policy(string permission) => $"policy.permission.{permission}";
}
