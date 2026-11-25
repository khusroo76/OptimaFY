using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.IdentityEngine.Domain;
using OptimaFY.IdentityEngine.Persistence;

namespace OptimaFY.IdentityEngine.Application;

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
    private readonly IdentityDbContext _db;
    private readonly ISystemClock _clock;
    private readonly TokenService _tokens;

    public AgentDirectory(IdentityDbContext db, ISystemClock clock, TokenService tokens)
    {
        _db = db;
        _clock = clock;
        _tokens = tokens;
    }

    public async Task<Result<AgentResponse>> RegisterAsync(
        AgentRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        var roles = request.Roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim().ToLowerInvariant())
            .ToArray();

        var unknown = roles.Where(role => !Roles.All.Contains(role)).ToArray();

        if (unknown.Length > 0)
        {
            return Result<AgentResponse>.Fail(AppError.Validation(
                nameof(request.Roles), $"Unknown role(s): {string.Join(", ", unknown)}."));
        }

        if (roles.Length == 0 || string.IsNullOrWhiteSpace(request.EmployeeCode))
        {
            return Result<AgentResponse>.Fail(AppError.Validation(
                nameof(request.EmployeeCode), "An employee code and at least one role are required."));
        }

        var now = _clock.UtcNow;

        var agent = await _db.Agents
            .FirstOrDefaultAsync(item => item.EmployeeCode == request.EmployeeCode, cancellationToken);

        if (agent is null)
        {
            agent = Agent.Register(
                request.EmployeeCode, request.Email, request.FullName, request.Branch, roles, now);

            _db.Agents.Add(agent);
        }
        else
        {
            agent.Update(request.Email, request.FullName, request.Branch, roles);
        }

        Enqueue(EventTypes.IdentityAgentUpserted, agent, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<AgentResponse>.Ok(AgentResponse.From(agent));
    }

    public async Task<Result<AgentResponse>> DeactivateAsync(
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(item => item.Id == agentId, cancellationToken);

        if (agent is null)
        {
            return Result<AgentResponse>.Fail(ErrorCodes.NotFound, $"Agent {agentId} does not exist.");
        }

        var now = _clock.UtcNow;
        agent.Deactivate(now);

        Enqueue(EventTypes.IdentityAgentDeactivated, agent, now);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<AgentResponse>.Ok(AgentResponse.From(agent));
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

        var agents = await query.OrderBy(agent => agent.OpenCaseload).ToArrayAsync(cancellationToken);

        return agents
            .Where(agent => string.IsNullOrWhiteSpace(role)
                            || agent.Roles.Contains(role, StringComparer.OrdinalIgnoreCase))
            .Select(AgentResponse.From)
            .ToArray();
    }

    /// <summary>Auto-assignment: the active agent holding the role with the smallest open caseload.</summary>
    public async Task<Result<AgentResponse>> SelectForAssignmentAsync(
        string role,
        CancellationToken cancellationToken = default)
    {
        var agents = await _db.Agents
            .AsNoTracking()
            .Where(agent => agent.IsActive)
            .OrderBy(agent => agent.OpenCaseload)
            .ThenBy(agent => agent.CreatedAt)
            .ToArrayAsync(cancellationToken);

        var candidate = agents.FirstOrDefault(agent =>
            agent.Roles.Contains(role, StringComparer.OrdinalIgnoreCase));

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

        return Result<TokenResponse>.Ok(
            _tokens.Issue(agent.Id, agent.FullName, agent.Roles, actor, agent.Branch));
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
            applicant.Id, applicant.FullName, [Roles.Applicant], CaseActor.Applicant));
    }

    private void Enqueue(string eventType, Agent agent, DateTimeOffset now) =>
        _db.Enqueue(Topics.IdentityEvents, eventType,
            new IdentityEventPayload(agent.Id, agent.EmployeeCode, agent.Email, agent.Roles, agent.IsActive),
            now, EventContext.System);
}
