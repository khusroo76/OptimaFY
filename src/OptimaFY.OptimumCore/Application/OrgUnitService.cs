using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

public sealed record OrgUnitResponse(
    Guid Id,
    string Code,
    string Name,
    OrgUnitLevel Level,
    Guid? ParentId,
    string Path,
    bool IsActive,
    Guid? LeaderAgentId,
    int MemberCount,
    int ChildCount);

public sealed record CreateOrgUnitRequest(string Code, string Name, Guid? ParentId);

public sealed record UpdateOrgUnitRequest(string Name, Guid? LeaderAgentId);

public sealed record MoveOrgUnitRequest(Guid? ParentId);

/// <summary>
/// Owns the organisation hierarchy. The five-level shape and the invariants H1-H13 are enforced
/// here (see <c>docs/wiki/13-OptimumCore.md</c>); the materialised <see cref="OrgUnit.Path"/> is what
/// makes "everything under this branch" a prefix query instead of a recursive walk.
/// </summary>
public sealed class OrgUnitService
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;

    public OrgUnitService(OptimumCoreDbContext db, ISystemClock clock, UserAuditLog audit)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
    }

    public async Task<PagedResponse<OrgUnitResponse>> ListAsync(
        Guid? parentId,
        OrgUnitLevel? level,
        string? search,
        bool includeInactive,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var query = _db.OrgUnits.AsNoTracking();

        if (parentId is not null)
        {
            query = query.Where(unit => unit.ParentId == parentId);
        }

        if (level is not null)
        {
            query = query.Where(unit => unit.Level == level);
        }

        if (!includeInactive)
        {
            query = query.Where(unit => unit.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();

            query = query.Where(unit => unit.Code.ToLower().Contains(term) || unit.Name.ToLower().Contains(term));
        }

        var window = await query
            .OrderBy(unit => unit.Path)
            .ToPagedResponseAsync(page, cancellationToken);

        var counts = await CountsAsync(window.Items.Select(unit => unit.Id).ToArray(), cancellationToken);

        return new PagedResponse<OrgUnitResponse>(
            window.Items.Select(unit => Map(unit, counts)).ToArray(),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    public async Task<Result<OrgUnitResponse>> GetAsync(Guid unitId, CancellationToken cancellationToken = default)
    {
        var unit = await _db.OrgUnits.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == unitId, cancellationToken);

        return unit is null
            ? Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitNotFound, $"Organisation unit {unitId} does not exist.")
            : Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
    }

    /// <summary>H1/H3/H5/H10: a child hangs from an active parent exactly one level above it.</summary>
    public async Task<Result<OrgUnitResponse>> CreateAsync(
        CreateOrgUnitRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = OrgUnit.NormaliseCode(request.Code);

        if (!IsValidCode(code))
        {
            return Result<OrgUnitResponse>.Fail(AppError.Validation(
                nameof(request.Code), "A code of 1-50 letters, digits, dashes or underscores is required."));
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Result<OrgUnitResponse>.Fail(AppError.Validation(
                nameof(request.Name), "A name is required."));
        }

        if (request.ParentId is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLevelInvalid,
                "A parent unit is required; only the bootstrap creates the root.");
        }

        if (await _db.OrgUnits.AnyAsync(unit => unit.Code == code, cancellationToken))
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitCodeExists,
                $"An organisation unit with code '{code}' already exists.");
        }

        var parent = await _db.OrgUnits
            .FirstOrDefaultAsync(unit => unit.Id == request.ParentId, cancellationToken);

        if (parent is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {request.ParentId} does not exist.");
        }

        if (!parent.IsActive)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitInactive,
                $"Parent unit '{parent.Code}' is deactivated.");
        }

        if (parent.Level >= OrgUnitLevel.Team)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLevelInvalid,
                $"'{parent.Code}' is level {(int)parent.Level}; the hierarchy is {OrgUnit.MaxDepth} levels deep.");
        }

        var unit = OrgUnit.CreateChild(code, request.Name, parent, _clock.UtcNow);

        _db.OrgUnits.Add(unit);

        _audit.Record(UserAuditActions.OrgUnitCreated, AuditEntityTypes.OrgUnit, unit.Id,
            $"{unit.Code} created under {parent.Code} at level {(int)unit.Level}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
    }

    /// <summary>H2: the hierarchy has exactly one root; the bootstrap creates it once.</summary>
    public async Task<Result<OrgUnit>> EnsureRootAsync(
        string code,
        string name,
        CancellationToken cancellationToken = default)
    {
        var normalised = OrgUnit.NormaliseCode(code);

        var root = await _db.OrgUnits
            .FirstOrDefaultAsync(unit => unit.Code == normalised, cancellationToken);

        if (root is not null)
        {
            return Result<OrgUnit>.Ok(root);
        }

        var existing = await _db.OrgUnits
            .FirstOrDefaultAsync(unit => unit.Level == OrgUnitLevel.Organization, cancellationToken);

        if (existing is not null)
        {
            return Result<OrgUnit>.Fail(ErrorCodes.OrgUnitRootExists,
                $"The hierarchy already has root '{existing.Code}'.");
        }

        root = OrgUnit.CreateRoot(normalised, name, _clock.UtcNow);

        _db.OrgUnits.Add(root);

        _audit.Record(UserAuditActions.OrgUnitCreated, AuditEntityTypes.OrgUnit, root.Id,
            $"Root unit {root.Code} created.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnit>.Ok(root);
    }

    /// <summary>Renames a unit and hands leadership to an active member (H11).</summary>
    public async Task<Result<OrgUnitResponse>> UpdateAsync(
        Guid unitId,
        UpdateOrgUnitRequest request,
        CancellationToken cancellationToken = default)
    {
        var unit = await _db.OrgUnits.FirstOrDefaultAsync(item => item.Id == unitId, cancellationToken);

        if (unit is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {unitId} does not exist.");
        }

        if (!string.IsNullOrWhiteSpace(request.Name) && request.Name.Trim() != unit.Name)
        {
            var previous = unit.Name;

            unit.Rename(request.Name);

            _audit.Record(UserAuditActions.OrgUnitRenamed, AuditEntityTypes.OrgUnit, unit.Id,
                $"{unit.Code} renamed from '{previous}' to '{unit.Name}'.");
        }

        if (request.LeaderAgentId != unit.LeaderAgentId)
        {
            if (request.LeaderAgentId is not null)
            {
                var leader = await _db.Agents.AsNoTracking()
                    .FirstOrDefaultAsync(agent => agent.Id == request.LeaderAgentId, cancellationToken);

                if (leader is null || !leader.IsActive)
                {
                    return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLeaderNotMember,
                        $"User {request.LeaderAgentId} does not exist or is deactivated.");
                }

                if (leader.OrgUnitId != unit.Id)
                {
                    return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLeaderNotMember,
                        $"'{leader.EmployeeCode}' is not a member of '{unit.Code}'.");
                }
            }

            unit.SetLeader(request.LeaderAgentId);

            _audit.Record(UserAuditActions.OrgUnitLeaderChanged, AuditEntityTypes.OrgUnit, unit.Id,
                request.LeaderAgentId is null
                    ? $"{unit.Code} has no leader."
                    : $"{unit.Code} is now led by user {request.LeaderAgentId}.");
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
    }

    /// <summary>H4/H6/H7/H8: level is fixed, no cycles, and the subtree's paths move with it.</summary>
    public async Task<Result<OrgUnitResponse>> MoveAsync(
        Guid unitId,
        Guid? parentId,
        CancellationToken cancellationToken = default)
    {
        var unit = await _db.OrgUnits.FirstOrDefaultAsync(item => item.Id == unitId, cancellationToken);

        if (unit is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {unitId} does not exist.");
        }

        if (unit.IsRoot)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLevelInvalid, "The root unit cannot be moved.");
        }

        if (parentId is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLevelInvalid,
                "A destination parent is required; units cannot become roots.");
        }

        if (parentId == unit.ParentId)
        {
            return Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
        }

        var parent = await _db.OrgUnits
            .FirstOrDefaultAsync(item => item.Id == parentId, cancellationToken);

        if (parent is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {parentId} does not exist.");
        }

        if (!parent.IsActive)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitInactive,
                $"Parent unit '{parent.Code}' is deactivated.");
        }

        if (unit.Contains(parent))
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitCycle,
                $"'{unit.Code}' cannot move under '{parent.Code}': that would make the hierarchy cyclic.");
        }

        if (parent.Level + 1 != unit.Level)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitLevelInvalid,
                $"'{unit.Code}' is level {(int)unit.Level}; its parent must be level {(int)unit.Level - 1}.");
        }

        var oldPrefix = unit.Path;
        var newPrefix = $"{parent.Path}{unit.Code}/";

        var descendants = await _db.OrgUnits
            .Where(item => item.Path.StartsWith(oldPrefix) && item.Id != unit.Id)
            .ToArrayAsync(cancellationToken);

        unit.AttachTo(parent);

        foreach (var descendant in descendants)
        {
            descendant.Rebase(oldPrefix, newPrefix);
        }

        _audit.Record(UserAuditActions.OrgUnitMoved, AuditEntityTypes.OrgUnit, unit.Id,
            $"{unit.Code} moved under {parent.Code}; {descendants.Length} descendant(s) re-pathed.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
    }

    /// <summary>H9/H10: no active children or members may remain; reactivation needs an active parent.</summary>
    public async Task<Result<OrgUnitResponse>> SetActiveAsync(
        Guid unitId,
        bool active,
        CancellationToken cancellationToken = default)
    {
        var unit = await _db.OrgUnits.FirstOrDefaultAsync(item => item.Id == unitId, cancellationToken);

        if (unit is null)
        {
            return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {unitId} does not exist.");
        }

        if (unit.IsActive == active)
        {
            return Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
        }

        if (!active)
        {
            if (await _db.OrgUnits.AnyAsync(
                    child => child.ParentId == unit.Id && child.IsActive, cancellationToken))
            {
                return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitHasChildren,
                    $"'{unit.Code}' still has active child units; deactivate them first.");
            }

            if (await _db.Agents.AnyAsync(
                    agent => agent.OrgUnitId == unit.Id && agent.IsActive, cancellationToken))
            {
                return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitHasMembers,
                    $"'{unit.Code}' still has active members; move them first.");
            }

            unit.SetLeader(null);
            unit.Deactivate(_clock.UtcNow);

            _audit.Record(UserAuditActions.OrgUnitDeactivated, AuditEntityTypes.OrgUnit, unit.Id,
                $"{unit.Code} deactivated.");
        }
        else
        {
            if (unit.ParentId is not null)
            {
                var parentActive = await _db.OrgUnits
                    .AnyAsync(parent => parent.Id == unit.ParentId && parent.IsActive, cancellationToken);

                if (!parentActive)
                {
                    return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitInactive,
                        $"'{unit.Code}' cannot be reactivated while its parent is deactivated.");
                }
            }

            unit.Activate();

            _audit.Record(UserAuditActions.OrgUnitActivated, AuditEntityTypes.OrgUnit, unit.Id,
                $"{unit.Code} reactivated.");
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnitResponse>.Ok(Map(unit, await CountsAsync([unit.Id], cancellationToken)));
    }

    private static bool IsValidCode(string code) =>
        code.Length is > 0 and <= 50 && code.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private sealed record UnitCounts(
        IReadOnlyDictionary<Guid, int> Members,
        IReadOnlyDictionary<Guid, int> Children);

    private async Task<UnitCounts> CountsAsync(Guid[] unitIds, CancellationToken cancellationToken)
    {
        if (unitIds.Length == 0)
        {
            return new UnitCounts(new Dictionary<Guid, int>(), new Dictionary<Guid, int>());
        }

        var members = await _db.Agents.AsNoTracking()
            .Where(agent => agent.OrgUnitId != null && unitIds.Contains(agent.OrgUnitId.Value))
            .GroupBy(agent => agent.OrgUnitId!.Value)
            .Select(group => new { UnitId = group.Key, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        var children = await _db.OrgUnits.AsNoTracking()
            .Where(unit => unit.ParentId != null && unitIds.Contains(unit.ParentId.Value))
            .GroupBy(unit => unit.ParentId!.Value)
            .Select(group => new { UnitId = group.Key, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        return new UnitCounts(
            members.ToDictionary(row => row.UnitId, row => row.Count),
            children.ToDictionary(row => row.UnitId, row => row.Count));
    }

    private static OrgUnitResponse Map(OrgUnit unit, UnitCounts counts) => new(
        unit.Id,
        unit.Code,
        unit.Name,
        unit.Level,
        unit.ParentId,
        unit.Path,
        unit.IsActive,
        unit.LeaderAgentId,
        counts.Members.GetValueOrDefault(unit.Id),
        counts.Children.GetValueOrDefault(unit.Id));
}
