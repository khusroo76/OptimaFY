using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.IdentityEngine.Application;

namespace OptimaFY.IdentityEngine.Endpoints;

public static class IdentityEndpoints
{
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/api/auth").WithTags("Authentication");

        auth.MapPost("/agent-token", (
                AgentTokenRequest request,
                AgentDirectory directory,
                CancellationToken cancellationToken) =>
                directory.IssueAgentTokenAsync(request.EmployeeCode, cancellationToken).ToApiResultAsync())
            .AllowAnonymous()
            .WithName("AgentToken");

        auth.MapPost("/applicant-token", (
                ApplicantTokenRequest request,
                AgentDirectory directory,
                CancellationToken cancellationToken) =>
                directory.IssueApplicantTokenAsync(request, cancellationToken).ToApiResultAsync())
            .AllowAnonymous()
            .WithName("ApplicantToken");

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
