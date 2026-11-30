using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>Anonymous token issuance: staff by employee code, IMS applicants by external id.</summary>
public static class TokenEndpoints
{
    public static IEndpointRouteBuilder MapTokenEndpoints(this IEndpointRouteBuilder endpoints)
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

        return endpoints;
    }
}
