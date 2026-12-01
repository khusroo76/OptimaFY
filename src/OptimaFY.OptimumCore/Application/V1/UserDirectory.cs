using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.V1;

/// <summary>
/// The v1 roster read model and the thin adapter over <see cref="UserAdmin"/>. The split exists so the
/// v0 endpoints keep answering their own shape while v1 joins in the extras it needs (org-unit path,
/// unit leader, whether a password has ever been set) without a second round trip per row — and so all
/// of it is exercisable from a test with no HTTP in the way.
/// </summary>
public sealed class UserDirectory
{
    private static readonly string[] NoRoles = [];

    private readonly OptimumCoreDbContext _db;
    private readonly UserAdmin _users;

    public UserDirectory(OptimumCoreDbContext db, UserAdmin users)
    {
        _db = db;
        _users = users;
    }

    public async Task<Result<V1Page<V1UserItem>>> ListAsync(
        V1UserQuery query,
        CancellationToken cancellationToken = default)
    {
        bool? active;

        switch ((query.Status ?? "Active").Trim().ToLowerInvariant())
        {
            case "active":
                active = true;
                break;
            case "inactive":
                active = false;
                break;
            case "all":
                active = null;
                break;
            default:
                return Result<V1Page<V1UserItem>>.Fail(
                    AppError.Validation("status", "Status must be Active, Inactive or All."));
        }

        IQueryable<Agent> source = _db.Agents.AsNoTracking();

        if (active is not null)
        {
            var wantsActive = active.Value;

            source = source.Where(agent => agent.IsActive == wantsActive);
        }

        if (query.OrgUnitId is not null)
        {
            source = source.Where(agent => agent.OrgUnitId == query.OrgUnitId);
        }

        if (!string.IsNullOrWhiteSpace(query.RoleCode))
        {
            var roleCode = query.RoleCode.Trim().ToLowerInvariant();

            source = source.Where(agent =>
                _db.UserRoles.Any(row => row.AgentId == agent.Id && row.RoleCode == roleCode));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();

            source = source.Where(agent =>
                agent.EmployeeCode.ToLower().Contains(term)
                || agent.Email.ToLower().Contains(term)
                || agent.FullName.ToLower().Contains(term));
        }

        var descending = string.Equals(query.SortDirection?.Trim(), "desc", StringComparison.OrdinalIgnoreCase);

        IOrderedQueryable<Agent>? ordered = (query.SortBy ?? "employeeCode").Trim().ToLowerInvariant() switch
        {
            "employeecode" => descending
                ? source.OrderByDescending(agent => agent.EmployeeCode)
                : source.OrderBy(agent => agent.EmployeeCode),
            "employeename" => descending
                ? source.OrderByDescending(agent => agent.FullName).ThenBy(agent => agent.EmployeeCode)
                : source.OrderBy(agent => agent.FullName).ThenBy(agent => agent.EmployeeCode),
            "createdat" => descending
                ? source.OrderByDescending(agent => agent.CreatedAt).ThenBy(agent => agent.EmployeeCode)
                : source.OrderBy(agent => agent.CreatedAt).ThenBy(agent => agent.EmployeeCode),
            _ => null,
        };

        if (ordered is null)
        {
            return Result<V1Page<V1UserItem>>.Fail(AppError.Validation(
                "sortBy", "Sort by employeeCode, employeeName or createdAt."));
        }

        var window = await ordered.ToPagedResponseAsync(
            V1Paging.Normalise(query.PageNumber, query.PageSize), cancellationToken);

        return Result<V1Page<V1UserItem>>.Ok(new V1Page<V1UserItem>(
            await BuildAsync(window.Items, cancellationToken),
            new V1Pagination(window.Page, window.PageSize, window.TotalCount, window.TotalPages)));
    }

    public async Task<Result<V1UserItem>> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);

        if (agent is null)
        {
            return Result<V1UserItem>.Fail(ErrorCodes.UserNotFound, $"User {userId} does not exist.");
        }

        var built = await BuildAsync([agent], cancellationToken);

        return Result<V1UserItem>.Ok(built[0]);
    }

    public async Task<Result<V1UserItem>> CreateAsync(
        V1CreateUserRequest request,
        CancellationToken cancellationToken = default) =>
        await WrapAsync(
            _users.CreateAsync(
                new CreateUserRequest(
                    request.EmployeeCode,
                    request.Email,
                    request.EmployeeName,
                    request.Gender,
                    ResolveRoles(request),
                    request.OrgUnitId,
                    Branch: null,
                    request.Password),
                cancellationToken),
            cancellationToken);

    public Task<Result<V1UserItem>> UpdateAsync(
        Guid userId,
        V1UpdateUserRequest request,
        CancellationToken cancellationToken = default) =>
        WrapAsync(
            _users.UpdateAsync(
                userId,
                new UpdateUserRequest(request.EmployeeName, request.Email, request.Branch),
                cancellationToken),
            cancellationToken);

    public Task<Result<V1UserItem>> SetRolesAsync(
        Guid userId,
        V1SetRolesRequest request,
        CancellationToken cancellationToken = default) =>
        WrapAsync(_users.SetRolesAsync(userId, request.RoleCodes, cancellationToken), cancellationToken);

    public Task<Result<V1UserItem>> SetActiveAsync(
        Guid userId,
        bool active,
        CancellationToken cancellationToken = default) =>
        WrapAsync(
            active
                ? _users.ActivateAsync(userId, cancellationToken)
                : _users.DeactivateAsync(userId, cancellationToken),
            cancellationToken);

    public Task<Result<V1UserItem>> ResetPasswordAsync(
        Guid userId,
        string? newPassword,
        CancellationToken cancellationToken = default) =>
        WrapAsync(
            _users.ResetPasswordAsync(userId, new SetPasswordRequest(newPassword ?? string.Empty), cancellationToken),
            cancellationToken);

    public Task<Result<V1UserItem>> AssignOrgUnitAsync(
        Guid userId,
        Guid? orgUnitId,
        CancellationToken cancellationToken = default) =>
        WrapAsync(_users.AssignOrgUnitAsync(userId, orgUnitId, cancellationToken), cancellationToken);

    /// <summary><c>roleCodes</c> wins over the single <c>roleCode</c>; neither means "no roles", which fails validation later.</summary>
    private static IReadOnlyList<string> ResolveRoles(V1CreateUserRequest request) =>
        request.RoleCodes is { Count: > 0 }
            ? request.RoleCodes
            : string.IsNullOrWhiteSpace(request.RoleCode) ? NoRoles : [request.RoleCode.Trim()];

    /// <summary>
    /// Runs a write through <see cref="UserAdmin"/> and then re-reads the row, so a response always
    /// carries the joined fields (org-unit path, credential state) rather than the bare agent.
    /// </summary>
    private async Task<Result<V1UserItem>> WrapAsync(
        Task<Result<UserResponse>> operation,
        CancellationToken cancellationToken)
    {
        var result = await operation;

        return result.IsSuccess
            ? await GetAsync(result.Value.Id, cancellationToken)
            : Result<V1UserItem>.Fail(result.Error!);
    }

    /// <summary>
    /// One query for roles, one for credentials, one for units — never one per row, so a 200-row page
    /// costs four round trips in total.
    /// </summary>
    private async Task<V1UserItem[]> BuildAsync(
        IReadOnlyList<Agent> agents,
        CancellationToken cancellationToken)
    {
        if (agents.Count == 0)
        {
            return [];
        }

        var ids = agents.Select(agent => agent.Id).ToArray();

        var roleRows = await _db.UserRoles.AsNoTracking()
            .Where(row => ids.Contains(row.AgentId))
            .ToArrayAsync(cancellationToken);

        var rolesByAgent = roleRows
            .GroupBy(row => row.AgentId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(row => row.RoleCode)
                    .OrderBy(code => code, StringComparer.Ordinal)
                    .ToArray());

        var credentials = await _db.Credentials.AsNoTracking()
            .Where(credential => credential.UserType == UserType.Internal && ids.Contains(credential.SubjectId))
            .ToArrayAsync(cancellationToken);

        var credentialsByAgent = credentials.ToDictionary(credential => credential.SubjectId);

        var unitIds = agents
            .Where(agent => agent.OrgUnitId is not null)
            .Select(agent => agent.OrgUnitId!.Value)
            .Distinct()
            .ToArray();

        OrgUnit[] units = unitIds.Length == 0
            ? []
            : await _db.OrgUnits.AsNoTracking()
                .Where(unit => unitIds.Contains(unit.Id))
                .ToArrayAsync(cancellationToken);

        var unitsById = units.ToDictionary(unit => unit.Id);

        return agents.Select(agent => Map(
            agent,
            rolesByAgent.TryGetValue(agent.Id, out var granted) ? granted : agent.Roles,
            credentialsByAgent.TryGetValue(agent.Id, out var credential) ? credential : null,
            agent.OrgUnitId is not null && unitsById.TryGetValue(agent.OrgUnitId.Value, out var unit) ? unit : null))
            .ToArray();
    }

    private static V1UserItem Map(
        Agent agent,
        IReadOnlyList<string> roles,
        CoreCredential? credential,
        OrgUnit? unit) => new(
        agent.Id,
        agent.EmployeeCode,
        agent.FullName,
        agent.Email,
        agent.Gender,
        agent.Branch,
        roles,
        agent.OrgUnitId,
        unit?.Path,
        unit?.LeaderAgentId,
        agent.IsActive ? "Active" : "Inactive",
        agent.OpenCaseload,
        PasswordSet: credential is not null,
        FirstLoginRequired: credential?.LastSignInAt is null,
        credential?.LastSignInAt,
        credential?.PasswordChangedAt,
        agent.CreatedAt,
        agent.DeactivatedAt);
}

