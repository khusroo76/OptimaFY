using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// The staff roster. These routes keep their original contracts after the move out of
/// IdentityEngine: the gateway, the smoke scripts and CaseEngine's assignment client call them.
/// </summary>
public static class AgentEndpoints
{
    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var agents = endpoints.MapGroup("/api/agents").WithTags("Agent roster");

        agents.MapPost("/", (
                AgentRegistrationRequest request,
                AgentDirectory directory,
                CancellationToken cancellationToken) =>
                directory.RegisterAsync(request, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.Administrator)
            .WithName("RegisterAgent");

        agents.MapGet("/", async (
                string? role,
                bool? includeInactive,
                AgentDirectory directory,
                CancellationToken cancellationToken) =>
                Results.Ok(await directory.ListAsync(role, includeInactive == true, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("ListAgents");

        agents.MapPost("/{agentId:guid}/deactivate", (
                Guid agentId,
                AgentDirectory directory,
                CancellationToken cancellationToken) =>
                directory.DeactivateAsync(agentId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Administrator)
            .WithName("DeactivateAgent");

        // Auto-assignment: CaseEngine asks for the next agent instead of holding the roster itself.
        agents.MapGet("/next", (
                string role,
                AgentDirectory directory,
                CancellationToken cancellationToken) =>
                directory.SelectForAssignmentAsync(role, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService)
            .WithName("NextAgentForAssignment");

        return endpoints;
    }
}
