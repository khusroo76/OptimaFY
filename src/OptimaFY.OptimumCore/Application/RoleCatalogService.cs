using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

public sealed record RoleResponse(
    string Code, string Name, string Description, bool IsSystem, IReadOnlyList<string> Permissions);

public sealed record PermissionResponse(string Code, string Area, string Description)
{
    public static PermissionResponse From(Permission permission) =>
        new(permission.Code, permission.Area, permission.Description);
}

public sealed record UpsertRoleRequest(string? Name, string? Description, IReadOnlyList<string>? Permissions);

/// <summary>
/// Reads and edits the role catalogue. Grants are data, not code: an administrator can widen a
/// bundle without a deployment, and because tokens carry the resulting permission claims, a change
/// takes effect on the next token rather than at the next request.
/// </summary>
public sealed class RoleCatalogService
{
    private readonly OptimumCoreDbContext _db;
    private readonly UserAuditLog _audit;

    public RoleCatalogService(OptimumCoreDbContext db, UserAuditLog audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IReadOnlyList<RoleResponse>> ListAsync(CancellationToken cancellationToken = default)
    {
        var roles = await _db.Roles.AsNoTracking().OrderBy(role => role.Code).ToArrayAsync(cancellationToken);
        var grants = await _db.RolePermissions.AsNoTracking().ToArrayAsync(cancellationToken);
        var permissions = grants
            .GroupBy(grant => grant.RoleCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(grant => grant.PermissionCode)
                    .OrderBy(code => code, StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.OrdinalIgnoreCase);

        return roles
            .Select(role => new RoleResponse(
                role.Code, role.Name, role.Description, role.IsSystem,
                permissions.TryGetValue(role.Code, out var granted) ? granted : []))
            .ToArray();
    }

    public async Task<IReadOnlyList<PermissionResponse>> ListPermissionsAsync(
        CancellationToken cancellationToken = default)
    {
        var permissions = await _db.Permissions.AsNoTracking()
            .OrderBy(permission => permission.Code)
            .ToArrayAsync(cancellationToken);

        return permissions.Select(PermissionResponse.From).ToArray();
    }

    /// <summary>Creates a role, or replaces its name, description and bundle when it already exists.</summary>
    public async Task<Result<RoleResponse>> UpsertAsync(
        string code,
        UpsertRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        var roleCode = (code ?? string.Empty).Trim().ToLowerInvariant();

        if (roleCode.Length is 0 or > 50)
        {
            return Result<RoleResponse>.Fail(AppError.Validation("code", "A role code of 1-50 characters is required."));
        }

        var permissions = (request.Permissions ?? [])
            .Where(permission => !string.IsNullOrWhiteSpace(permission))
            .Select(permission => permission.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();

        var unknown = await UnknownPermissionsAsync(permissions, cancellationToken);

        if (unknown.Length > 0)
        {
            return Result<RoleResponse>.Fail(AppError.Validation(
                nameof(request.Permissions), $"Unknown permission(s): {string.Join(", ", unknown)}."));
        }

        var role = await _db.Roles.FirstOrDefaultAsync(item => item.Code == roleCode, cancellationToken);
        var isNew = role is null;

        if (role is not null && AccessCatalog.IsImmutable(role.Code))
        {
            return Result<RoleResponse>.Fail(ErrorCodes.RoleImmutable,
                $"'{role.Code}' is a system role whose permissions are fixed.");
        }

        if (isNew)
        {
            role = Role.Define(roleCode, request.Name ?? roleCode, request.Description ?? string.Empty);

            _db.Roles.Add(role);
        }
        else
        {
            role!.Update(request.Name ?? role.Name, request.Description ?? role.Description);
        }

        var existing = await _db.RolePermissions
            .Where(grant => grant.RoleCode == roleCode)
            .ToArrayAsync(cancellationToken);

        _db.RolePermissions.RemoveRange(existing);
        _db.RolePermissions.AddRange(permissions.Select(permission => RolePermission.Grant(roleCode, permission)));

        _audit.Record(
            isNew ? UserAuditActions.RoleCreated : UserAuditActions.RoleUpdated,
            AuditEntityTypes.Role,
            null,
            $"Role '{roleCode}' now grants: {(permissions.Length == 0 ? "nothing" : string.Join(", ", permissions))}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<RoleResponse>.Ok(new RoleResponse(
            role!.Code, role.Name, role.Description, role.IsSystem, permissions));
    }

    /// <summary>Union of the permissions the given role slugs grant; this is what a token carries.</summary>
    public async Task<string[]> PermissionsForRolesAsync(
        IEnumerable<string> roleCodes,
        CancellationToken cancellationToken = default)
    {
        var codes = roleCodes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (codes.Length == 0)
        {
            return [];
        }

        var permissions = await _db.RolePermissions.AsNoTracking()
            .Where(grant => codes.Contains(grant.RoleCode))
            .Select(grant => grant.PermissionCode)
            .ToArrayAsync(cancellationToken);

        return permissions.Distinct(StringComparer.Ordinal).OrderBy(code => code, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Role slugs from <paramref name="candidates"/> the catalogue does not know.</summary>
    public async Task<string[]> UnknownRolesAsync(
        IEnumerable<string> candidates,
        CancellationToken cancellationToken = default)
    {
        var codes = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (codes.Length == 0)
        {
            return [];
        }

        var known = await _db.Roles.AsNoTracking()
            .Where(role => codes.Contains(role.Code))
            .Select(role => role.Code)
            .ToArrayAsync(cancellationToken);

        return codes
            .Where(code => !known.Contains(code, StringComparer.OrdinalIgnoreCase))
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>True when a role may be attached to a person: the machine credentials may not.</summary>
    public static bool IsAssignableToUser(string roleCode) =>
        !string.Equals(roleCode, Roles.Internal, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(roleCode, Roles.Integration, StringComparison.OrdinalIgnoreCase)
        // A PRO is an external principal in its own table, never a role a staff member may hold.
        && !string.Equals(roleCode, Roles.Pro, StringComparison.OrdinalIgnoreCase);

    private async Task<string[]> UnknownPermissionsAsync(
        IReadOnlyCollection<string> permissions,
        CancellationToken cancellationToken)
    {
        if (permissions.Count == 0)
        {
            return [];
        }

        var known = await _db.Permissions.AsNoTracking()
            .Where(permission => permissions.Contains(permission.Code))
            .Select(permission => permission.Code)
            .ToArrayAsync(cancellationToken);

        return permissions.Where(code => !known.Contains(code, StringComparer.OrdinalIgnoreCase)).ToArray();
    }
}
