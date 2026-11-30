using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

public sealed record UserResponse(
    Guid Id,
    string EmployeeCode,
    string Email,
    string FullName,
    string Branch,
    IReadOnlyList<string> Roles,
    Guid? OrgUnitId,
    bool IsActive,
    int OpenCaseload,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeactivatedAt);

public sealed record RegisterUserRequest(
    string EmployeeCode,
    string Email,
    string FullName,
    string Branch,
    IReadOnlyList<string> Roles,
    Guid? OrgUnitId = null);

public sealed record AssignOrgUnitRequest(Guid? OrgUnitId);

/// <summary>
/// The staff roster's write path and paged read model. It is an upsert on employee code because the
/// BRD treats that code as the identity an HR feed reconciles against; role rows and the
/// denormalised <c>RolesCsv</c> cache are always written together.
/// </summary>
public sealed class UserAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly RoleCatalogService _roles;
    private readonly UserAuditLog _audit;

    public UserAdmin(OptimumCoreDbContext db, ISystemClock clock, RoleCatalogService roles, UserAuditLog audit)
    {
        _db = db;
        _clock = clock;
        _roles = roles;
        _audit = audit;
    }

    public async Task<Result<UserResponse>> RegisterAsync(
        RegisterUserRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.EmployeeCode))
        {
            return Result<UserResponse>.Fail(AppError.Validation(
                nameof(request.EmployeeCode), "An employee code is required."));
        }

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return Result<UserResponse>.Fail(AppError.Validation(
                nameof(request.FullName), "A full name is required."));
        }

        if (!MailAddress.TryCreate(request.Email, out _))
        {
            return Result<UserResponse>.Fail(AppError.Validation(
                nameof(request.Email), "A valid email address is required."));
        }

        var roles = request.Roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim().ToLowerInvariant())
            .Distinct()
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

        if (roles.Length == 0)
        {
            return Result<UserResponse>.Fail(AppError.Validation(
                nameof(request.Roles), "At least one role is required."));
        }

        var machine = roles.Where(role => !RoleCatalogService.IsAssignableToUser(role)).ToArray();

        if (machine.Length > 0)
        {
            return Result<UserResponse>.Fail(AppError.Validation(
                nameof(request.Roles),
                $"Machine role(s) cannot be granted to a person: {string.Join(", ", machine)}."));
        }

        var unknown = await _roles.UnknownRolesAsync(roles, cancellationToken);

        if (unknown.Length > 0)
        {
            return Result<UserResponse>.Fail(AppError.Validation(
                nameof(request.Roles), $"Unknown role(s): {string.Join(", ", unknown)}."));
        }

        var employeeCode = request.EmployeeCode.Trim();
        var email = request.Email.Trim().ToLowerInvariant();
        var emailOwner = await _db.Agents.AsNoTracking()
            .FirstOrDefaultAsync(agent => agent.Email == email, cancellationToken);

        if (emailOwner is not null && emailOwner.EmployeeCode != employeeCode)
        {
            return Result<UserResponse>.Fail(ErrorCodes.Conflict,
                $"Email '{email}' already belongs to '{emailOwner.EmployeeCode}'.");
        }

        if (request.OrgUnitId is not null)
        {
            var unit = await _db.OrgUnits
                .FirstOrDefaultAsync(item => item.Id == request.OrgUnitId, cancellationToken);

            if (unit is null)
            {
                return Result<UserResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                    $"Organisation unit {request.OrgUnitId} does not exist.");
            }

            if (!unit.IsActive)
            {
                return Result<UserResponse>.Fail(ErrorCodes.OrgUnitInactive,
                    $"Organisation unit '{unit.Code}' is deactivated.");
            }
        }

        var agent = await _db.Agents
            .FirstOrDefaultAsync(item => item.EmployeeCode == employeeCode, cancellationToken);
        var now = _clock.UtcNow;

        if (agent is null)
        {
            agent = Agent.Register(employeeCode, email, request.FullName, request.Branch, roles, now);
            agent.SetOrgUnit(request.OrgUnitId);

            _db.Agents.Add(agent);

            _audit.Record(UserAuditActions.UserRegistered, AuditEntityTypes.User, agent.Id,
                $"{employeeCode} registered with role(s) {string.Join(", ", roles)}.");
        }
        else
        {
            var previousRoles = agent.Roles.OrderBy(role => role, StringComparer.Ordinal).ToArray();

            agent.Update(email, request.FullName, request.Branch, roles);

            if (request.OrgUnitId is not null && agent.OrgUnitId != request.OrgUnitId)
            {
                agent.SetOrgUnit(request.OrgUnitId);

                _audit.Record(UserAuditActions.UserOrgUnitChanged, AuditEntityTypes.User, agent.Id,
                    $"{employeeCode} moved to organisation unit {request.OrgUnitId}.");
            }

            _audit.Record(UserAuditActions.UserUpdated, AuditEntityTypes.User, agent.Id,
                $"{employeeCode} updated; roles [{string.Join(", ", previousRoles)}] -> [{string.Join(", ", roles)}].");
        }

        await ReplaceRoleRowsAsync(agent.Id, roles, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>Paged roster read: exact role filtering, substring search, one extra query for roles.</summary>
    public async Task<PagedResponse<UserResponse>> ListAsync(
        string? search,
        string? role,
        Guid? orgUnitId,
        bool includeInactive,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Agents.AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(agent => agent.IsActive);
        }

        if (orgUnitId is not null)
        {
            query = query.Where(agent => agent.OrgUnitId == orgUnitId);
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            var roleCode = role.Trim().ToLowerInvariant();

            query = query.Where(agent =>
                _db.UserRoles.Any(row => row.AgentId == agent.Id && row.RoleCode == roleCode));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();

            query = query.Where(agent =>
                agent.EmployeeCode.ToLower().Contains(term)
                || agent.Email.ToLower().Contains(term)
                || agent.FullName.ToLower().Contains(term));
        }

        var window = await query
            .OrderBy(agent => agent.FullName)
            .ThenBy(agent => agent.EmployeeCode)
            .ToPagedResponseAsync(page, cancellationToken);

        var roles = await RolesForAsync(window.Items.Select(agent => agent.Id).ToArray(), cancellationToken);

        return new PagedResponse<UserResponse>(
            window.Items.Select(agent => Map(agent, roles)).ToArray(),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    public async Task<Result<UserResponse>> GetAsync(Guid agentId, CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == agentId, cancellationToken);

        return agent is null
            ? Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {agentId} does not exist.")
            : Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>H12: a leader is deactivated only after the unit has been handed to someone else.</summary>
    public async Task<Result<UserResponse>> DeactivateAsync(
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == agentId, cancellationToken);

        if (agent is null)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {agentId} does not exist.");
        }

        if (!agent.IsActive)
        {
            return Result<UserResponse>.Fail(ErrorCodes.Conflict, $"User '{agent.EmployeeCode}' is already deactivated.");
        }

        var leads = await _db.OrgUnits.AnyAsync(
            unit => unit.LeaderAgentId == agent.Id && unit.IsActive, cancellationToken);

        if (leads)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserLeadsOrgUnit,
                $"'{agent.EmployeeCode}' leads an active organisation unit; hand the unit over first.");
        }

        agent.Deactivate(_clock.UtcNow);

        _audit.Record(UserAuditActions.UserDeactivated, AuditEntityTypes.User, agent.Id,
            $"{agent.EmployeeCode} deactivated.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>H12: one unit per user; a leader cannot be moved away from the unit they lead.</summary>
    public async Task<Result<UserResponse>> AssignOrgUnitAsync(
        Guid agentId,
        Guid? orgUnitId,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == agentId, cancellationToken);

        if (agent is null)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {agentId} does not exist.");
        }

        if (orgUnitId is not null)
        {
            var unit = await _db.OrgUnits
                .FirstOrDefaultAsync(item => item.Id == orgUnitId, cancellationToken);

            if (unit is null)
            {
                return Result<UserResponse>.Fail(ErrorCodes.OrgUnitNotFound,
                    $"Organisation unit {orgUnitId} does not exist.");
            }

            if (!unit.IsActive)
            {
                return Result<UserResponse>.Fail(ErrorCodes.OrgUnitInactive,
                    $"Organisation unit '{unit.Code}' is deactivated.");
            }
        }

        var led = await _db.OrgUnits.AsNoTracking()
            .Where(unit => unit.LeaderAgentId == agent.Id && unit.IsActive)
            .Select(unit => (Guid?)unit.Id)
            .ToArrayAsync(cancellationToken);

        if (led.Any(unitId => unitId != orgUnitId))
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserLeadsOrgUnit,
                $"'{agent.EmployeeCode}' leads an organisation unit; hand it over before moving them.");
        }

        agent.SetOrgUnit(orgUnitId);

        _audit.Record(UserAuditActions.UserOrgUnitChanged, AuditEntityTypes.User, agent.Id,
            orgUnitId is null
                ? $"{agent.EmployeeCode} removed from their organisation unit."
                : $"{agent.EmployeeCode} assigned to organisation unit {orgUnitId}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    private async Task ReplaceRoleRowsAsync(
        Guid agentId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken)
    {
        var existing = await _db.UserRoles
            .Where(row => row.AgentId == agentId)
            .ToArrayAsync(cancellationToken);

        _db.UserRoles.RemoveRange(existing);
        _db.UserRoles.AddRange(roles.Select(role => UserRole.Grant(agentId, role)));
    }

    private async Task<UserResponse> ToResponseAsync(Agent agent, CancellationToken cancellationToken)
    {
        var roles = await RolesForAsync([agent.Id], cancellationToken);

        return Map(agent, roles);
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> RolesForAsync(
        Guid[] agentIds,
        CancellationToken cancellationToken)
    {
        if (agentIds.Length == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<string>>();
        }

        var rows = await _db.UserRoles.AsNoTracking()
            .Where(row => agentIds.Contains(row.AgentId))
            .ToArrayAsync(cancellationToken);

        return rows
            .GroupBy(row => row.AgentId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(row => row.RoleCode)
                    .OrderBy(code => code, StringComparer.Ordinal)
                    .ToArray());
    }

    private static UserResponse Map(Agent agent, IReadOnlyDictionary<Guid, IReadOnlyList<string>> roles) => new(
        agent.Id,
        agent.EmployeeCode,
        agent.Email,
        agent.FullName,
        agent.Branch,
        roles.TryGetValue(agent.Id, out var granted) ? granted : agent.Roles,
        agent.OrgUnitId,
        agent.IsActive,
        agent.OpenCaseload,
        agent.CreatedAt,
        agent.DeactivatedAt);
}
