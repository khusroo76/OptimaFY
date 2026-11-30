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

    public static readonly string[] All =
    [
        UsersRead, UsersWrite, UsersDeactivate, RolesRead, RolesWrite, OrgRead, OrgWrite, AuditRead,
    ];

    /// <summary>Policy name registered for a permission by <see cref="PermissionPolicies"/>.</summary>
    public static string Policy(string permission) => $"policy.permission.{permission}";
}
