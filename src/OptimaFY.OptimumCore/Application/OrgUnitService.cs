using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// One node of the tree, flattened for a screen. The calendar members are null for the three levels that
/// do not own one; <see cref="UtcWorkdayStart"/>/<see cref="UtcWorkdayEnd"/> are the same window the TAT
/// clock compares against, echoed back so a caller never has to redo the offset arithmetic.
/// </summary>
public sealed record OrgUnitResponse(
    Guid Id,
    string Code,
    string Name,
    OrgUnitLevel Level,
    string LevelName,
    Guid? ParentId,
    string? ParentCode,
    string? ParentName,
    string Path,
    bool IsActive,
    Guid? LeaderAgentId,
    int MemberCount,
    int ChildCount,
    int TeamMemberCount,
    string? CountryCode,
    string? CountryName,
    string? CityName,
    IReadOnlyList<string> WorkingDays,
    TimeOnly? WorkdayStart,
    TimeOnly? WorkdayEnd,
    int? GmtOffsetMinutes,
    TimeOnly? UtcWorkdayStart,
    TimeOnly? UtcWorkdayEnd,
    DateTimeOffset CreatedAt);

/// <summary>
/// The office calendar (U1-U4). Required on a <see cref="OrgUnitLevel.Unit"/> and refused on every other
/// level, because a working week that is not anchored to an office cannot answer "is the UAE desk open".
/// </summary>
public sealed record UnitCalendarRequest(
    string? CountryCode,
    string? CityName,
    IReadOnlyList<string>? WorkingDays,
    TimeOnly? WorkdayStart,
    TimeOnly? WorkdayEnd,
    int? GmtOffsetMinutes);

/// <summary>
/// Create body. <paramref name="Calendar"/> must be present when the parent is a
/// <see cref="OrgUnitLevel.Department"/> (the child is a Unit) and must be absent otherwise.
/// </summary>
public sealed record CreateOrgUnitRequest(
    string Code,
    string Name,
    Guid? ParentId,
    UnitCalendarRequest? Calendar = null);

/// <summary>
/// Update body. Every member is optional; sending <paramref name="Calendar"/> replaces the window,
/// setting <paramref name="ClearCalendar"/> empties it (only meaningful before a unit has members).
/// </summary>
public sealed record UpdateOrgUnitRequest(
    string Name,
    Guid? LeaderAgentId,
    UnitCalendarRequest? Calendar = null,
    bool ClearCalendar = false);

public sealed record MoveOrgUnitRequest(Guid? ParentId);

/// <summary>Insert-or-update body: <paramref name="Id"/> absent creates, present updates.</summary>
public sealed record SaveOrgUnitRequest(
    Guid? Id,
    string? Code,
    string? Name,
    Guid? ParentId,
    Guid? LeaderAgentId,
    UnitCalendarRequest? Calendar,
    bool? IsActive);

/// <summary>Every write of a node echoes what changed, which is what the audit trail shows.</summary>
public sealed record OrgUnitSaveResponse(OrgUnitResponse Unit, IReadOnlyList<string> Changes);

/// <summary>A node plus its own audit history, for the unit screen's side panel.</summary>
public sealed record OrgUnitAuditResponse(OrgUnitResponse Unit, IReadOnlyList<UserAuditEntry> History);

/// <summary>A picker row: enough to choose a node, nothing more.</summary>
public sealed record OrgUnitLookupItem(Guid Id, string Code, string Name, OrgUnitLevel Level, string Path);

/// <summary>
/// Owns the organisation hierarchy. The four-level shape and the invariants H1-H16 are enforced here
/// (see <c>docs/wiki/13-OptimumCore.md</c>); the materialised <see cref="OrgUnit.Path"/> is what makes
/// "everything under this branch" a prefix query instead of a recursive walk.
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

        var lookups = await LookupsAsync(window.Items, cancellationToken);

        return new PagedResponse<OrgUnitResponse>(
            window.Items.Select(unit => Map(unit, lookups)).ToArray(),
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
            : Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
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
                $"'{parent.Code}' is a {parent.Level} and cannot have children: the hierarchy is " +
                $"Organization -> Department -> Unit -> Team ({OrgUnit.MaxDepth} levels).");
        }

        var calendar = await ValidateCalendarAsync(
            parent.Level + 1, request.Calendar, cancellationToken);

        if (calendar.IsFailure)
        {
            return Result<OrgUnitResponse>.Fail(calendar.Error!);
        }

        var unit = OrgUnit.CreateChild(code, request.Name, parent, _clock.UtcNow);

        if (calendar.Value is not null)
        {
            unit.SetCalendar(
                calendar.Value.CountryCode,
                calendar.Value.CityName,
                calendar.Value.WorkingDaysCsv,
                calendar.Value.WorkdayStart,
                calendar.Value.WorkdayEnd,
                calendar.Value.GmtOffsetMinutes);
        }

        _db.OrgUnits.Add(unit);

        _audit.Record(UserAuditActions.OrgUnitCreated, AuditEntityTypes.OrgUnit, unit.Id,
            $"{unit.Code} created under {parent.Code} as a {unit.Level}.");

        if (calendar.Value is not null)
        {
            _audit.Record(UserAuditActions.OrgUnitCalendarChanged, AuditEntityTypes.OrgUnit, unit.Id,
                $"{unit.Code} opened on {calendar.Value.WorkingDaysCsv} " +
                $"{calendar.Value.WorkdayStart:HH:mm}-{calendar.Value.WorkdayEnd:HH:mm} " +
                $"GMT{FormatOffset(calendar.Value.GmtOffsetMinutes)} ({calendar.Value.CountryCode}/{calendar.Value.CityName}).");
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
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

        if (request.ClearCalendar && unit.HasCalendar)
        {
            unit.ClearCalendar();

            _audit.Record(UserAuditActions.OrgUnitCalendarChanged, AuditEntityTypes.OrgUnit, unit.Id,
                $"{unit.Code} no longer carries an office calendar.");
        }
        else if (request.Calendar is not null)
        {
            var calendar = await ValidateCalendarAsync(unit.Level, request.Calendar, cancellationToken);

            if (calendar.IsFailure)
            {
                return Result<OrgUnitResponse>.Fail(calendar.Error!);
            }

            unit.SetCalendar(
                calendar.Value!.CountryCode,
                calendar.Value.CityName,
                calendar.Value.WorkingDaysCsv,
                calendar.Value.WorkdayStart,
                calendar.Value.WorkdayEnd,
                calendar.Value.GmtOffsetMinutes);

            _audit.Record(UserAuditActions.OrgUnitCalendarChanged, AuditEntityTypes.OrgUnit, unit.Id,
                $"{unit.Code} now works {calendar.Value.WorkingDaysCsv} " +
                $"{calendar.Value.WorkdayStart:HH:mm}-{calendar.Value.WorkdayEnd:HH:mm} " +
                $"GMT{FormatOffset(calendar.Value.GmtOffsetMinutes)} ({calendar.Value.CountryCode}/{calendar.Value.CityName}).");
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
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
            return Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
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

        return Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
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
            return Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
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

            // H16: a team with staff in it is still someone's working group, even if nobody is *seated*
            // in the node itself (seat is the Unit, membership is the Team).
            var teamMembers = await _db.TeamMemberships
                .CountAsync(membership => membership.TeamOrgUnitId == unit.Id, cancellationToken);

            if (teamMembers > 0)
            {
                return Result<OrgUnitResponse>.Fail(ErrorCodes.OrgUnitHasMembers,
                    $"'{unit.Code}' still has {teamMembers} team member(s); remove them first.");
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

        return Result<OrgUnitResponse>.Ok(Map(unit, await LookupsAsync([unit], cancellationToken)));
    }

    /// <summary>
    /// U5': a staff member is bound to exactly one node, and that node must be a Unit or a Team — never
    /// the root or a department, because neither answers "which office, which calendar".
    /// </summary>
    public static bool IsSeat(OrgUnit unit) => unit.Level is OrgUnitLevel.Unit or OrgUnitLevel.Team;

    /// <summary>
    /// Walks up to the owning office: a binding to a Team resolves to the Unit above it, so the calendar
    /// is the same whether the roster seats the person in the office or in one of its teams. Null when the
    /// binding is the root, which has no office.
    /// </summary>
    public async Task<OrgUnit?> ResolveUnitAsync(
        Guid? orgUnitId,
        CancellationToken cancellationToken = default)
    {
        if (orgUnitId is null)
        {
            return null;
        }

        var current = await _db.OrgUnits.AsNoTracking()
            .FirstOrDefaultAsync(unit => unit.Id == orgUnitId, cancellationToken);

        for (var hop = 0; current is not null && current.Level != OrgUnitLevel.Unit && hop < OrgUnit.MaxDepth; hop++)
        {
            var parentId = current.ParentId;

            current = parentId is null
                ? null
                : await _db.OrgUnits.AsNoTracking()
                    .FirstOrDefaultAsync(unit => unit.Id == parentId.Value, cancellationToken);
        }

        return current;
    }

    /// <summary>
    /// The node plus its own audit history (A2): the unit screen shows "who changed this office and when"
    /// without a second endpoint, and the trail is read-only by construction.
    /// </summary>
    public async Task<Result<OrgUnitAuditResponse>> GetWithAuditAsync(
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        var unit = await _db.OrgUnits.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == unitId, cancellationToken);

        if (unit is null)
        {
            return Result<OrgUnitAuditResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {unitId} does not exist.");
        }

        var history = await _db.AuditEntries.AsNoTracking()
            .Where(entry => entry.EntityId == unitId && entry.EntityType == AuditEntityTypes.OrgUnit)
            .OrderByDescending(entry => entry.OccurredAt)
            .Take(100)
            .ToArrayAsync(cancellationToken);

        return Result<OrgUnitAuditResponse>.Ok(
            new OrgUnitAuditResponse(Map(unit, await LookupsAsync([unit], cancellationToken)), history));
    }

    /// <summary>
    /// A picker feed, capped so a caller cannot pull the whole tree by accident. Active nodes only:
    /// a deactivated office must not be selectable for new staff.
    /// </summary>
    public async Task<Result<IReadOnlyList<OrgUnitLookupItem>>> LookupAsync(
        OrgUnitLevel? level,
        Guid? parentId,
        string? search,
        CancellationToken cancellationToken = default)
    {
        var query = _db.OrgUnits.AsNoTracking().Where(unit => unit.IsActive);

        if (level is not null)
        {
            query = query.Where(unit => unit.Level == level);
        }

        if (parentId is not null)
        {
            query = query.Where(unit => unit.ParentId == parentId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();

            query = query.Where(unit => unit.Code.ToLower().Contains(term) || unit.Name.ToLower().Contains(term));
        }

        var rows = await query
            .OrderBy(unit => unit.Path)
            .Take(500)
            .Select(unit => new { unit.Id, unit.Code, unit.Name, unit.Level, unit.Path })
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<OrgUnitLookupItem>>.Ok(
            rows.Select(row => new OrgUnitLookupItem(row.Id, row.Code, row.Name, row.Level, row.Path)).ToArray());
    }

    /// <summary>
    /// Insert-or-update, the shape the master-data grid posts. <c>Id</c> absent creates (which needs a
    /// <c>ParentId</c>); <c>Id</c> present updates. A code is immutable because it is baked into every
    /// descendant's <see cref="OrgUnit.Path"/>, so a code change is a rename of the node plus a move of
    /// its children — refused here and done through <c>MoveAsync</c> instead.
    /// </summary>
    public async Task<Result<OrgUnitSaveResponse>> SaveAsync(
        SaveOrgUnitRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Id is null)
        {
            var created = await CreateAsync(
                new CreateOrgUnitRequest(
                    request.Code ?? string.Empty,
                    request.Name ?? string.Empty,
                    request.ParentId,
                    request.Calendar),
                cancellationToken);

            return created.IsSuccess
                ? Result<OrgUnitSaveResponse>.Ok(new OrgUnitSaveResponse(created.Value, ["created"]))
                : Result<OrgUnitSaveResponse>.Fail(created.Error!);
        }

        var existing = await _db.OrgUnits.AsNoTracking()
            .FirstOrDefaultAsync(unit => unit.Id == request.Id, cancellationToken);

        if (existing is null)
        {
            return Result<OrgUnitSaveResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                $"Organisation unit {request.Id} does not exist.");
        }

        if (!string.IsNullOrWhiteSpace(request.Code)
            && OrgUnit.NormaliseCode(request.Code) != existing.Code)
        {
            return Result<OrgUnitSaveResponse>.Fail(ErrorCodes.OrgUnitCodeExists,
                $"'{existing.Code}' cannot be recoded to '{request.Code}': codes are part of every descendant's path.");
        }

        var changes = new List<string>();

        var updated = await UpdateAsync(
            existing.Id,
            new UpdateOrgUnitRequest(
                request.Name ?? existing.Name,
                request.LeaderAgentId ?? existing.LeaderAgentId,
                request.Calendar),
            cancellationToken);

        if (updated.IsFailure)
        {
            return Result<OrgUnitSaveResponse>.Fail(updated.Error!);
        }

        if (request.Name is not null && request.Name.Trim() != existing.Name)
        {
            changes.Add("renamed");
        }

        if (request.Calendar is not null)
        {
            changes.Add("calendar");
        }

        if (request.IsActive is not null && request.IsActive.Value != existing.IsActive)
        {
            var toggled = await SetActiveAsync(existing.Id, request.IsActive.Value, cancellationToken);

            if (toggled.IsFailure)
            {
                return Result<OrgUnitSaveResponse>.Fail(toggled.Error!);
            }

            changes.Add(request.IsActive.Value ? "activated" : "deactivated");

            return Result<OrgUnitSaveResponse>.Ok(new OrgUnitSaveResponse(toggled.Value, changes));
        }

        return Result<OrgUnitSaveResponse>.Ok(new OrgUnitSaveResponse(updated.Value, changes));
    }

    /// <summary>A calendar that passed validation, ready to be written to a node.</summary>
    private sealed record ValidatedCalendar(
        string CountryCode,
        string CityName,
        string WorkingDaysCsv,
        TimeOnly WorkdayStart,
        TimeOnly WorkdayEnd,
        int GmtOffsetMinutes);

    /// <summary>
    /// U1-U4. Only a <see cref="OrgUnitLevel.Unit"/> may carry a calendar, and it must: a working week
    /// that is not anchored to an office cannot answer "is the UAE desk open at 18:00 on Thursday".
    /// </summary>
    private async Task<Result<ValidatedCalendar?>> ValidateCalendarAsync(
        OrgUnitLevel level,
        UnitCalendarRequest? request,
        CancellationToken cancellationToken)
    {
        if (level != OrgUnitLevel.Unit)
        {
            return request is null
                ? Result<ValidatedCalendar?>.Ok(null)
                : Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarNotAllowed,
                    $"Only an office (Unit) carries a calendar; a {level} does not.");
        }

        if (request is null)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarRequired,
                "A Unit needs an office calendar: country, city, working week, working day and GMT offset.");
        }

        var countryCode = (request.CountryCode ?? string.Empty).Trim().ToUpperInvariant();

        if (countryCode.Length != 2)
        {
            return Result<ValidatedCalendar?>.Fail(AppError.Validation(
                "calendar.countryCode", "A two-letter ISO country code is required."));
        }

        var country = await _db.Countries.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Code == countryCode, cancellationToken);

        if (country is null)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.CountryNotFound,
                $"Country '{countryCode}' does not exist in the master.");
        }

        if (!country.IsActive)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.CountryInactive,
                $"Country '{countryCode}' is deactivated and cannot host an office.");
        }

        var city = (request.CityName ?? string.Empty).Trim();

        if (city.Length is 0 or > 100)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarInvalid,
                "A city of 1-100 characters is required.");
        }

        if (request.WorkingDays is not { Count: > 0 })
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarRequired,
                "At least one working day is required.");
        }

        var days = string.Join(',', request.WorkingDays);

        var weekError = WorkingWeek.Validate(days);

        if (weekError is not null)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarInvalid, weekError);
        }

        var week = WorkingWeek.Parse(days);

        if (request.WorkdayStart is null || request.WorkdayEnd is null)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarRequired,
                "A working day start and end are required.");
        }

        if (request.WorkdayEnd <= request.WorkdayStart)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarInvalid,
                $"The working day must end after it starts ('{request.WorkdayStart:HH:mm}' to '{request.WorkdayEnd:HH:mm}').");
        }

        if (request.GmtOffsetMinutes is null)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarRequired,
                "A GMT offset in minutes is required (180 is GMT+3).");
        }

        if (request.GmtOffsetMinutes is < -720 or > 840)
        {
            return Result<ValidatedCalendar?>.Fail(ErrorCodes.OrgUnitCalendarInvalid,
                "A GMT offset of -720 to 840 minutes is required (-12:00 to +14:00).");
        }

        return Result<ValidatedCalendar?>.Ok(new ValidatedCalendar(
            countryCode,
            city,
            week.ToCsv(),
            request.WorkdayStart.Value,
            request.WorkdayEnd.Value,
            request.GmtOffsetMinutes.Value));
    }

    /// <summary>Formats a minute offset the way a UI shows it: <c>+03:00</c>, <c>-05:30</c>.</summary>
    private static string FormatOffset(int minutes)
    {
        var sign = minutes < 0 ? "-" : "+";
        var absolute = Math.Abs(minutes);

        return $"{sign}{absolute / 60:00}:{absolute % 60:00}";
    }

    private static bool IsValidCode(string code) =>

        code.Length is > 0 and <= 50 && code.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    /// <summary>
    /// Everything a page of nodes needs, in four queries: head-count, child count, team head-count, the
    /// parent names and the country names. Never one query per row.
    /// </summary>
    private sealed record UnitLookups(
        IReadOnlyDictionary<Guid, int> Members,
        IReadOnlyDictionary<Guid, int> Children,
        IReadOnlyDictionary<Guid, int> TeamMembers,
        IReadOnlyDictionary<Guid, OrgUnit> Parents,
        IReadOnlyDictionary<string, string> Countries)
    {
        public static readonly UnitLookups Empty = new(
            new Dictionary<Guid, int>(),
            new Dictionary<Guid, int>(),
            new Dictionary<Guid, int>(),
            new Dictionary<Guid, OrgUnit>(),
            new Dictionary<string, string>());
    }

    private async Task<UnitLookups> LookupsAsync(
        IReadOnlyList<OrgUnit> units,
        CancellationToken cancellationToken)
    {
        if (units.Count == 0)
        {
            return UnitLookups.Empty;
        }

        var unitIds = units.Select(unit => unit.Id).ToArray();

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

        var teamMembers = await _db.TeamMemberships.AsNoTracking()
            .Where(membership => unitIds.Contains(membership.TeamOrgUnitId))
            .GroupBy(membership => membership.TeamOrgUnitId)
            .Select(group => new { TeamId = group.Key, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        var parentIds = units
            .Where(unit => unit.ParentId is not null)
            .Select(unit => unit.ParentId!.Value)
            .Distinct()
            .ToArray();

        var parents = parentIds.Length == 0
            ? []
            : await _db.OrgUnits.AsNoTracking()
                .Where(unit => parentIds.Contains(unit.Id))
                .ToArrayAsync(cancellationToken);

        var countryCodes = units
            .Where(unit => unit.CountryCode is not null)
            .Select(unit => unit.CountryCode!)
            .Distinct()
            .ToArray();

        var countries = countryCodes.Length == 0
            ? []
            : await _db.Countries.AsNoTracking()
                .Where(country => countryCodes.Contains(country.Code))
                .Select(country => new { country.Code, country.NameEn })
                .ToArrayAsync(cancellationToken);

        return new UnitLookups(
            members.ToDictionary(row => row.UnitId, row => row.Count),
            children.ToDictionary(row => row.UnitId, row => row.Count),
            teamMembers.ToDictionary(row => row.TeamId, row => row.Count),
            parents.ToDictionary(unit => unit.Id),
            countries.ToDictionary(row => row.Code, row => row.NameEn, StringComparer.OrdinalIgnoreCase));
    }

    private static OrgUnitResponse Map(OrgUnit unit, UnitLookups lookups)
    {
        var parent = unit.ParentId is not null && lookups.Parents.TryGetValue(unit.ParentId.Value, out var found)
            ? found
            : null;

        var utc = unit.HasCalendar ? unit.UtcWindow() : default;

        return new OrgUnitResponse(
            unit.Id,
            unit.Code,
            unit.Name,
            unit.Level,
            unit.Level.ToString(),
            unit.ParentId,
            parent?.Code,
            parent?.Name,
            unit.Path,
            unit.IsActive,
            unit.LeaderAgentId,
            lookups.Members.GetValueOrDefault(unit.Id),
            lookups.Children.GetValueOrDefault(unit.Id),
            lookups.TeamMembers.GetValueOrDefault(unit.Id),
            unit.CountryCode,
            unit.CountryCode is not null ? lookups.Countries.GetValueOrDefault(unit.CountryCode) : null,
            unit.CityName,
            SplitWorkingDays(unit.WorkingDaysCsv),
            unit.WorkdayStartTime,
            unit.WorkdayEndTime,
            unit.GmtOffsetMinutes,
            unit.HasCalendar ? utc.Start : null,
            unit.HasCalendar ? utc.End : null,
            unit.CreatedAt);
    }

    private static IReadOnlyList<string> SplitWorkingDays(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
