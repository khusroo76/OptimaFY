using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

public sealed record AgentRegistrationRequest(
    string EmployeeCode,
    string Email,
    string FullName,
    string Branch,
    IReadOnlyList<string> Roles);

public sealed record AgentResponse(
    Guid Id,
    string EmployeeCode,
    string Email,
    string FullName,
    string Branch,
    IReadOnlyList<string> Roles,
    bool IsActive,
    int OpenCaseload)
{
    public static AgentResponse From(Agent agent) => new(
        agent.Id, agent.EmployeeCode, agent.Email, agent.FullName, agent.Branch,
        agent.Roles, agent.IsActive, agent.OpenCaseload);

    /// <summary>Legacy view over the richer <see cref="UserResponse"/> the user module returns.</summary>
    public static AgentResponse From(UserResponse user) => new(
        user.Id, user.EmployeeCode, user.Email, user.FullName, user.Branch,
        user.Roles, user.IsActive, user.OpenCaseload);
}

public sealed record AgentTokenRequest(string EmployeeCode);

public sealed record ApplicantTokenRequest(string ExternalId, string Email, string? FullName);

public sealed record IdentityEventPayload(
    Guid AgentId, string EmployeeCode, string Email, IReadOnlyList<string> Roles, bool IsActive);

/// <summary>
/// The staff roster and the token issuer. CaseEngine asks <see cref="SelectForAssignmentAsync"/> for the
/// agent with the lowest open caseload (BRD auto-assignment rule) instead of picking one itself.
/// </summary>
public sealed class AgentDirectory
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly TokenService _tokens;
    private readonly UserAdmin _users;
    private readonly RoleCatalogService _roles;

    public AgentDirectory(
        OptimumCoreDbContext db,
        ISystemClock clock,
        TokenService tokens,
        UserAdmin users,
        RoleCatalogService roles)
    {
        _db = db;
        _clock = clock;
        _tokens = tokens;
        _users = users;
        _roles = roles;
    }

    public async Task<Result<AgentResponse>> RegisterAsync(
        AgentRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _users.RegisterAsync(
            new RegisterUserRequest(
                request.EmployeeCode, request.Email, request.FullName, request.Branch, request.Roles),
            cancellationToken);

        if (result.IsFailure)
        {
            return Result<AgentResponse>.Fail(result.Error!);
        }

        await EnqueueAsync(EventTypes.IdentityAgentUpserted, result.Value, cancellationToken);

        return Result<AgentResponse>.Ok(AgentResponse.From(result.Value));
    }

    public async Task<Result<AgentResponse>> DeactivateAsync(
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        var result = await _users.DeactivateAsync(agentId, cancellationToken);

        if (result.IsFailure)
        {
            return Result<AgentResponse>.Fail(result.Error!);
        }

        await EnqueueAsync(EventTypes.IdentityAgentDeactivated, result.Value, cancellationToken);

        return Result<AgentResponse>.Ok(AgentResponse.From(result.Value));
    }

    public async Task<IReadOnlyList<AgentResponse>> ListAsync(
        string? role,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Agents.AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(agent => agent.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            var roleCode = role.Trim().ToLowerInvariant();

            query = query.Where(agent =>
                _db.UserRoles.Any(row => row.AgentId == agent.Id && row.RoleCode == roleCode));
        }

        var agents = await query.OrderBy(agent => agent.OpenCaseload).ToArrayAsync(cancellationToken);

        return agents.Select(AgentResponse.From).ToArray();
    }

    /// <summary>Auto-assignment: the active agent holding the role with the smallest open caseload.</summary>
    public async Task<Result<AgentResponse>> SelectForAssignmentAsync(
        string role,
        CancellationToken cancellationToken = default)
    {
        var roleCode = (role ?? string.Empty).Trim().ToLowerInvariant();

        var candidate = await _db.Agents
            .AsNoTracking()
            .Where(agent => agent.IsActive
                            && _db.UserRoles.Any(row => row.AgentId == agent.Id && row.RoleCode == roleCode))
            .OrderBy(agent => agent.OpenCaseload)
            .ThenBy(agent => agent.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return candidate is null
            ? Result<AgentResponse>.Fail(ErrorCodes.NoAgentAvailable,
                $"No active '{role}' agent is available for assignment.")
            : Result<AgentResponse>.Ok(AgentResponse.From(candidate));
    }

    public async Task<Result<TokenResponse>> IssueAgentTokenAsync(
        string employeeCode,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents
            .FirstOrDefaultAsync(item => item.EmployeeCode == employeeCode, cancellationToken);

        if (agent is null)
        {
            return Result<TokenResponse>.Fail(ErrorCodes.NotFound,
                $"Agent '{employeeCode}' does not exist.");
        }

        if (!agent.IsActive)
        {
            return Result<TokenResponse>.Fail(ErrorCodes.Forbidden,
                $"Agent '{employeeCode}' is deactivated.");
        }

        var actor = CaseActorRoles.ToActor(agent.Roles);
        var permissions = await _roles.PermissionsForRolesAsync(agent.Roles, cancellationToken);

        return Result<TokenResponse>.Ok(_tokens.Issue(
            UserType.Internal, agent.Id, agent.FullName, agent.Roles, permissions, actor, agent.Branch));
    }

    public async Task<Result<TokenResponse>> IssueApplicantTokenAsync(
        ApplicantTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.ExternalId) || string.IsNullOrWhiteSpace(request.Email))
        {
            return Result<TokenResponse>.Fail(AppError.Validation(
                nameof(request.ExternalId), "An external id and an email are required."));
        }

        var applicant = await _db.Applicants
            .FirstOrDefaultAsync(item => item.ExternalId == request.ExternalId, cancellationToken);

        if (applicant is null)
        {
            applicant = Applicant.Register(
                request.ExternalId,
                request.Email,
                request.FullName ?? request.Email,
                _clock.UtcNow);

            _db.Applicants.Add(applicant);
            await _db.SaveChangesAsync(cancellationToken);
        }

        return Result<TokenResponse>.Ok(_tokens.Issue(
            UserType.Applicant, applicant.Id, applicant.FullName, [Roles.Applicant], [], CaseActor.Applicant));
    }

    private async Task EnqueueAsync(string eventType, UserResponse user, CancellationToken cancellationToken)
    {
        _db.Enqueue(Topics.IdentityEvents, eventType,
            new IdentityEventPayload(user.Id, user.EmployeeCode, user.Email, user.Roles, user.IsActive),
            _clock.UtcNow, EventContext.System);

        await _db.SaveChangesAsync(cancellationToken);
    }
}
