using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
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
    Guid? OrgUnitId = null,
    string? Password = null);

public sealed record AssignOrgUnitRequest(Guid? OrgUnitId);

/// <summary>An administrator reset. There is no current-password field: the caller holds <c>users.write</c>.</summary>
public sealed record SetPasswordRequest(string NewPassword);

/// <summary>
/// The v1 create body. Unlike <see cref="RegisterUserRequest"/> this cannot update an existing user:
/// the roster is created once and then edited field by field, so a create that loses a race answers
/// 409 instead of silently overwriting the account somebody else just registered.
/// </summary>
public sealed record CreateUserRequest(
    string? EmployeeCode,
    string? Email,
    string? FullName,
    string? Gender,
    IReadOnlyList<string> Roles,
    Guid? OrgUnitId,
    string? Branch = null,
    string? Password = null);

/// <summary>Editable roster fields. Omitted members keep their current value; the employee code is immutable.</summary>
public sealed record UpdateUserRequest(string? FullName = null, string? Email = null, string? Branch = null);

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
    private readonly CredentialStore _credentials;
    private readonly AuthSessions _sessions;
    private readonly ICurrentUser _currentUser;
    private readonly AuthOptions _authOptions;

    public UserAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        RoleCatalogService roles,
        UserAuditLog audit,
        CredentialStore credentials,
        AuthSessions sessions,
        ICurrentUser currentUser,
        IOptions<AuthOptions> authOptions)
    {
        _db = db;
        _clock = clock;
        _roles = roles;
        _audit = audit;
        _credentials = credentials;
        _sessions = sessions;
        _currentUser = currentUser;
        _authOptions = authOptions.Value;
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

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var passwordError = PasswordPolicy.Validate(request.Password, _authOptions);

            if (passwordError is not null)
            {
                return Result<UserResponse>.Fail(AppError.Validation(nameof(request.Password), passwordError));
            }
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

            if (!OrgUnitService.IsSeat(unit))
            {
                return Result<UserResponse>.Fail(ErrorCodes.OrgUnitNotSeat,
                    $"'{unit.Code}' is a {unit.Level}; staff are seated in a Unit (an office) or a Team, never the root or a department.");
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
        await ApplyPasswordAsync(agent, request.Password, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>
    /// An administrator reset. It exists because password sign-in is only usable if staff who were
    /// registered before it can be given a password; changing it again is the same call.
    /// </summary>
    public async Task<Result<UserResponse>> ResetPasswordAsync(
        Guid userId,
        SetPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);

        if (agent is null)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {userId} does not exist.");
        }

        if (!agent.IsActive)
        {
            return Result<UserResponse>.Fail(ErrorCodes.Forbidden,
                $"'{agent.EmployeeCode}' is deactivated; reactivate the account first.");
        }

        var passwordError = PasswordPolicy.Validate(request.NewPassword, _authOptions);

        if (passwordError is not null)
        {
            return Result<UserResponse>.Fail(AppError.Validation(PasswordPolicy.Field, passwordError));
        }

        await _credentials.SetPasswordAsync(
            UserType.Internal, agent.Id, agent.EmployeeCode, request.NewPassword, cancellationToken);

        // A reset is often how a compromised account is recovered, so the sessions that were opened under
        // the old password must not survive it. The revocation commits with the audit row below.
        await _sessions.RevokeAllAsync(UserType.Internal, agent.Id, "password-reset", cancellationToken);

        _audit.Record(UserAuditActions.UserPasswordChanged, AuditEntityTypes.User, agent.Id,
            $"{agent.EmployeeCode}'s password was reset by an administrator.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>
    /// Registration honours a password only when the principal has none yet: an HR feed that re-sends
    /// the roster must never silently reset a password somebody chose.
    /// </summary>
    private async Task ApplyPasswordAsync(Agent agent, string? password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            await _credentials.RenameAsync(UserType.Internal, agent.Id, agent.EmployeeCode, cancellationToken);

            return;
        }

        var existing = await _credentials.FindForSubjectAsync(UserType.Internal, agent.Id, cancellationToken);

        if (existing is not null)
        {
            await _credentials.RenameAsync(UserType.Internal, agent.Id, agent.EmployeeCode, cancellationToken);

            return;
        }

        await _credentials.SetPasswordAsync(
            UserType.Internal, agent.Id, agent.EmployeeCode, password, cancellationToken);

        _audit.Record(UserAuditActions.UserPasswordChanged, AuditEntityTypes.User, agent.Id,
            $"{agent.EmployeeCode} registered with a password.");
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

        // Two refusals that only the v1 route asks for: locking yourself out of the console, and
        // leaving the roster with nobody who can grant permissions back.
        if (_currentUser.IsAuthenticated && _currentUser.SubjectId == agent.Id)
        {
            return Result<UserResponse>.Fail(ErrorCodes.CannotDeactivateSelf,
                "You cannot deactivate your own account; ask another administrator to do it.");
        }

        if (agent.Roles.Contains(Roles.Admin, StringComparer.OrdinalIgnoreCase))
        {
            var activeAdmins = await _db.Agents.CountAsync(
                candidate => candidate.IsActive
                    && _db.UserRoles.Any(row => row.AgentId == candidate.Id && row.RoleCode == Roles.Admin),
                cancellationToken);

            if (activeAdmins <= 1)
            {
                return Result<UserResponse>.Fail(ErrorCodes.LastSuperAdmin,
                    $"'{agent.EmployeeCode}' is the last active administrator; grant admin to someone else first.");
            }
        }

        var leads = await _db.OrgUnits.AnyAsync(
            unit => unit.LeaderAgentId == agent.Id && unit.IsActive, cancellationToken);

        if (leads)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserLeadsOrgUnit,
                $"'{agent.EmployeeCode}' leads an active organisation unit; hand the unit over first.");
        }

        agent.Deactivate(_clock.UtcNow);

        // A deactivated principal must not keep working through a token it already holds; the revocation
        // commits with the audit row below, so the two cannot disagree.
        await _sessions.RevokeAllAsync(UserType.Internal, agent.Id, "deactivated", cancellationToken);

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

            if (!OrgUnitService.IsSeat(unit))
            {
                return Result<UserResponse>.Fail(ErrorCodes.OrgUnitNotSeat,
                    $"'{unit.Code}' is a {unit.Level}; staff are seated in a Unit (an office) or a Team, never the root or a department.");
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

    /// <summary>
    /// v1 create. Deliberately not an upsert: an HR feed that re-sends a row must not be able to reset
    /// a password or wipe a role set, so a second create answers 409 and the caller edits instead.
    /// </summary>
    public async Task<Result<UserResponse>> CreateAsync(
        CreateUserRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.EmployeeCode))
        {
            return Fail("employeeCode", "An employee code is required.");
        }

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return Fail("employeeName", "A full name is required.");
        }

        if (!MailAddress.TryCreate(request.Email, out _))
        {
            return Fail("email", "A valid email address is required.");
        }

        var gender = NormaliseGender(request.Gender);

        if (gender.IsFailure)
        {
            return Result<UserResponse>.Fail(gender.Error!);
        }

        var roles = await NormaliseRolesAsync(request.Roles, cancellationToken);

        if (roles.IsFailure)
        {
            return Result<UserResponse>.Fail(roles.Error!);
        }

        if (request.OrgUnitId is null)
        {
            return Fail("orgUnitId", "An organisation unit is required.");
        }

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

        if (!OrgUnitService.IsSeat(unit))
        {
            return Result<UserResponse>.Fail(ErrorCodes.OrgUnitNotSeat,
                $"'{unit.Code}' is a {unit.Level}; staff are seated in a Unit (an office) or a Team, never the root or a department.");
        }

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var passwordError = PasswordPolicy.Validate(request.Password, _authOptions);

            if (passwordError is not null)
            {
                return Fail("password", passwordError);
            }
        }

        var employeeCode = request.EmployeeCode.Trim();
        var email = request.Email.Trim().ToLowerInvariant();

        if (await _db.Agents.AnyAsync(agent => agent.EmployeeCode == employeeCode, cancellationToken))
        {
            return Result<UserResponse>.Fail(ErrorCodes.DuplicateEmployeeCode,
                $"Employee code '{employeeCode}' is already in use.");
        }

        if (await _db.Agents.AnyAsync(agent => agent.Email == email, cancellationToken))
        {
            return Result<UserResponse>.Fail(ErrorCodes.DuplicateEmail,
                $"Email '{email}' already belongs to another user.");
        }

        var branch = string.IsNullOrWhiteSpace(request.Branch) ? unit.Code : request.Branch.Trim();
        var created = Agent.Register(
            employeeCode, email, request.FullName.Trim(), branch, roles.Value, _clock.UtcNow, gender.Value);

        created.SetOrgUnit(unit.Id);

        _db.Agents.Add(created);

        await ReplaceRoleRowsAsync(created.Id, roles.Value, cancellationToken);
        await ApplyPasswordAsync(created, request.Password, cancellationToken);

        _audit.Record(UserAuditActions.UserRegistered, AuditEntityTypes.User, created.Id,
            $"{employeeCode} registered with role(s) {string.Join(", ", roles.Value)}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(created, cancellationToken));
    }

    /// <summary>Edits the mutable roster fields. A null member keeps its current value.</summary>
    public async Task<Result<UserResponse>> UpdateAsync(
        Guid userId,
        UpdateUserRequest request,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);

        if (agent is null)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {userId} does not exist.");
        }

        var fullName = string.IsNullOrWhiteSpace(request.FullName) ? agent.FullName : request.FullName.Trim();
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? agent.Branch : request.Branch.Trim();
        var email = agent.Email;

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            if (!MailAddress.TryCreate(request.Email, out _))
            {
                return Fail("email", "A valid email address is required.");
            }

            email = request.Email.Trim().ToLowerInvariant();

            var owner = await _db.Agents.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Email == email && item.Id != agent.Id, cancellationToken);

            if (owner is not null)
            {
                return Result<UserResponse>.Fail(ErrorCodes.DuplicateEmail,
                    $"Email '{email}' already belongs to '{owner.EmployeeCode}'.");
            }
        }

        agent.Update(email, fullName, branch, agent.Roles);

        _audit.Record(UserAuditActions.UserUpdated, AuditEntityTypes.User, agent.Id,
            $"{agent.EmployeeCode} updated: {fullName}, {email}, branch {branch}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>
    /// Replaces the whole role set. A replace rather than a grant/revoke pair because the editor sends
    /// the checkboxes as they now stand; both <see cref="UserRole"/> rows and the denormalised
    /// <c>RolesCsv</c> move together.
    /// </summary>
    public async Task<Result<UserResponse>> SetRolesAsync(
        Guid userId,
        IReadOnlyList<string>? roles,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);

        if (agent is null)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {userId} does not exist.");
        }

        var normalised = await NormaliseRolesAsync(roles, cancellationToken);

        if (normalised.IsFailure)
        {
            return Result<UserResponse>.Fail(normalised.Error!);
        }

        var previous = agent.Roles.OrderBy(role => role, StringComparer.Ordinal).ToArray();

        agent.SetRoles(normalised.Value);

        await ReplaceRoleRowsAsync(agent.Id, normalised.Value, cancellationToken);

        // A token carries the roles it was minted with, so a changed role set retires the sessions holding the
        // old one: a demotion has to take effect now, not when the access token happens to expire.
        if (!previous.SequenceEqual(normalised.Value, StringComparer.OrdinalIgnoreCase))
        {
            await _sessions.RevokeAllAsync(UserType.Internal, agent.Id, "roles-changed", cancellationToken);
        }

        _audit.Record(UserAuditActions.UserRolesChanged, AuditEntityTypes.User, agent.Id,
            $"{agent.EmployeeCode} roles [{string.Join(", ", previous)}] -> [{string.Join(", ", normalised.Value)}].");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>Brings a deactivated user back. Their password and role set are untouched.</summary>
    public async Task<Result<UserResponse>> ActivateAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);

        if (agent is null)
        {
            return Result<UserResponse>.Fail(ErrorCodes.UserNotFound, $"User {userId} does not exist.");
        }

        if (agent.IsActive)
        {
            return Result<UserResponse>.Fail(ErrorCodes.Conflict,
                $"User '{agent.EmployeeCode}' is already active.");
        }

        agent.Reactivate();

        _audit.Record(UserAuditActions.UserActivated, AuditEntityTypes.User, agent.Id,
            $"{agent.EmployeeCode} reactivated.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<UserResponse>.Ok(await ToResponseAsync(agent, cancellationToken));
    }

    /// <summary>Trims, lower-cases, de-duplicates and then checks the role codes a caller may grant.</summary>
    private async Task<Result<string[]>> NormaliseRolesAsync(
        IReadOnlyList<string>? roles,
        CancellationToken cancellationToken)
    {
        var normalised = (roles ?? [])
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim().ToLowerInvariant())
            .Distinct()
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

        if (normalised.Length == 0)
        {
            return Result<string[]>.Fail(AppError.Validation("roleCodes", "At least one role is required."));
        }

        var machine = normalised.Where(role => !RoleCatalogService.IsAssignableToUser(role)).ToArray();

        if (machine.Length > 0)
        {
            return Result<string[]>.Fail(AppError.Validation("roleCodes",
                $"Machine role(s) cannot be granted to a person: {string.Join(", ", machine)}."));
        }

        var unknown = await _roles.UnknownRolesAsync(normalised, cancellationToken);

        if (unknown.Length > 0)
        {
            return Result<string[]>.Fail(AppError.Validation("roleCodes",
                $"Unknown role(s): {string.Join(", ", unknown)}."));
        }

        return Result<string[]>.Ok(normalised);
    }

    /// <summary>Normalises <c>M</c>/<c>F</c> and refuses anything else; null stays null.</summary>
    private static Result<string?> NormaliseGender(string? gender)
    {
        if (string.IsNullOrWhiteSpace(gender))
        {
            return Result<string?>.Ok(null);
        }

        var value = gender.Trim().ToUpperInvariant();

        return value is "M" or "F"
            ? Result<string?>.Ok(value)
            : Result<string?>.Fail(AppError.Validation("gender", "Gender must be 'M' or 'F'."));
    }

    private static Result<UserResponse> Fail(string field, string message) =>
        Result<UserResponse>.Fail(AppError.Validation(field, message));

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
