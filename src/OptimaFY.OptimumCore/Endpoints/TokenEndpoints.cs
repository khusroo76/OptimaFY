using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// Token issuance. <c>POST /api/v1/core/auth/login</c> is the real sign-in: user type, identifier and
/// password, verified against <c>CoreCredentials</c>. The two legacy routes predate it and are gated by
/// <see cref="AuthOptions"/> — staff tokens are off by default, so an employee code alone cannot mint
/// one unless the host explicitly opts in.
/// </summary>
public static class TokenEndpoints
{
    public static IEndpointRouteBuilder MapTokenEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/api/auth").WithTags("Authentication");

        auth.MapPost("/agent-token", async (
                HttpContext http,
                AgentTokenRequest request,
                AgentDirectory directory,
                IOptions<AuthOptions> options,
                CancellationToken cancellationToken) =>
            {
                var denied = Deny(http, options.Value, "POST /api/auth/agent-token",
                    options.Value.AllowLegacyEmployeeCodeTokens);

                return denied ?? await directory
                    .IssueAgentTokenAsync(request.EmployeeCode, cancellationToken)
                    .ToApiResultAsync();
            })
            .AllowAnonymous()
            .WithName("AgentToken");

        auth.MapPost("/applicant-token", async (
                HttpContext http,
                ApplicantTokenRequest request,
                AgentDirectory directory,
                IOptions<AuthOptions> options,
                CancellationToken cancellationToken) =>
            {
                var denied = Deny(http, options.Value, "POST /api/auth/applicant-token",
                    options.Value.AllowApplicantExternalIdTokens);

                return denied ?? await directory
                    .IssueApplicantTokenAsync(request, cancellationToken)
                    .ToApiResultAsync();
            })
            .AllowAnonymous()
            .WithName("ApplicantToken");

        var v1 = endpoints.MapGroup("/api/v1/core/auth").WithTags("Authentication");

        v1.MapPost("/login", async (
                LoginRequest request,
                PasswordSignIn signIn,
                CancellationToken cancellationToken) =>
                (await signIn.SignInAsync(request, cancellationToken)).Match(
                    signedIn => V1Response.Ok(signedIn, "Authentication successful."),
                    error => V1Response.Fail(error, "password")))
            .AllowAnonymous()
            .WithName("PasswordLogin");

        v1.MapPost("/verify-otp", async (
                VerifyOtpRequest request,
                PasswordSignIn signIn,
                CancellationToken cancellationToken) =>
                (await signIn.VerifyOtpAsync(request, cancellationToken)).Match(
                    signedIn => V1Response.Ok(signedIn, "Authentication successful."),
                    error => V1Response.Fail(error, OtpChallenges.Field)))
            .AllowAnonymous()
            .WithName("VerifyLoginOtp");

        v1.MapGet("/password-policy", (IOptions<AuthOptions> options) =>
                V1Response.Ok(new V1PasswordPolicyResponse(options.Value.MinPasswordLength)))
            .AllowAnonymous()
            .WithName("PasswordPolicy");

        return endpoints;
    }

    /// <summary>Null when the route may answer; otherwise the envelope to return instead.</summary>
    private static IResult? Deny(HttpContext http, AuthOptions options, string route, bool enabled) =>
        LegacyTokenPolicy.Evaluate(enabled, route, options,
            http.Request.Headers[options.LegacyTokenHeaderName].ToString())?.ToApiResult();
}
