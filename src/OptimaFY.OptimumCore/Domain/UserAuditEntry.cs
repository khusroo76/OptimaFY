namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// Audit trail for user, role and organisation changes. Append-only: there is no update or delete
/// path, and the API only exposes reads (BRD §17 audit trails).
/// </summary>
public sealed class UserAuditEntry
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Subject id of the caller; <see cref="Guid.Empty"/> for the platform itself.</summary>
    public Guid ActorId { get; private set; }

    public string ActorName { get; private set; } = string.Empty;

    public string Action { get; private set; } = string.Empty;

    public string EntityType { get; private set; } = string.Empty;

    public Guid? EntityId { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    public static UserAuditEntry Record(
        DateTimeOffset at,
        Guid actorId,
        string actorName,
        string action,
        string entityType,
        Guid? entityId,
        string summary) => new()
    {
        OccurredAt = at,
        ActorId = actorId,
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "system" : actorName,
        Action = action,
        EntityType = entityType,
        EntityId = entityId,
        Summary = summary,
    };
}

/// <summary>Stable audit action names; clients and reports branch on these.</summary>
public static class UserAuditActions
{
    public const string UserRegistered = "user.registered";
    public const string UserUpdated = "user.updated";
    public const string UserDeactivated = "user.deactivated";
    public const string UserActivated = "user.activated";
    public const string UserRolesChanged = "user.roles-changed";
    public const string UserOrgUnitChanged = "user.org-unit-changed";
    public const string UserPasswordChanged = "user.password-changed";
    public const string RoleCreated = "role.created";
    public const string RoleUpdated = "role.updated";
    public const string OrgUnitCreated = "org-unit.created";
    public const string OrgUnitRenamed = "org-unit.renamed";
    public const string OrgUnitMoved = "org-unit.moved";
    public const string OrgUnitLeaderChanged = "org-unit.leader-changed";
    public const string OrgUnitDeactivated = "org-unit.deactivated";
    public const string OrgUnitActivated = "org-unit.activated";
}

/// <summary>Entity type discriminator used by the audit queries.</summary>
public static class AuditEntityTypes
{
    public const string User = "user";
    public const string Role = "role";
    public const string OrgUnit = "org-unit";
}
