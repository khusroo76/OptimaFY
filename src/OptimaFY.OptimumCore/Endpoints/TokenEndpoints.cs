using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// Token issuance and the session that outlives it. <c>POST /api/v1/core/auth/login</c> is the real
/// sign-in: user type, identifier and password, verified against <c>CoreCredentials</c>, answered with an
/// access token plus the refresh pair <c>/refresh</c> rotates and <c>/logout</c> kills. The two legacy
/// routes predate them and are gated by <see cref="AuthOptions"/> — staff tokens are off by default, so an
/// employee code alone cannot mint one unless the host explicitly opts in.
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

        // Rotation is anonymous by design: the refresh token is the credential, and requiring the expired
        // access token beside it would defeat the point of refreshing.
        v1.MapPost("/refresh", async (
                RefreshRequest? request,
                AuthSessions sessions,
                PasswordSignIn signIn,
                CancellationToken cancellationToken) =>
            {
                var rotated = await sessions.RefreshAsync(request?.RefreshToken, cancellationToken);

                if (rotated.IsFailure)
                {
                    return V1Response.Fail(rotated.Error!, RefreshRequest.Field);
                }

                return (await signIn.RefreshAsync(rotated.Value, cancellationToken)).Match(
                    signedIn => V1Response.Ok(signedIn, "Authentication successful."),
                    error => V1Response.Fail(error, RefreshRequest.Field));
            })
            .AllowAnonymous()
            .WithName("RefreshToken");

        // Logout takes the refresh token when the client still has it and always kills the access token
        // that authenticated the call, so "sign out" is true on this host and not just a forgotten token.
        v1.MapPost("/logout", async (
                RefreshRequest? request,
                ClaimsPrincipal principal,
                AuthSessions sessions,
                CancellationToken cancellationToken) =>
            {
                var outcome = await sessions.LogoutAsync(
                    request?.RefreshToken,
                    principal.FindFirst(OptimaFyClaims.TokenId)?.Value,
                    ExpiryOf(principal),
                    UserTypeOf(principal),
                    SubjectOf(principal),
                    cancellationToken);

                return V1Response.Ok(outcome, "Signed out.");
            })
            .RequireAuthorization()
            .WithName("Logout");

        v1.MapGet("/password-policy", (IOptions<AuthOptions> options) =>
                V1Response.Ok(V1PasswordPolicyResponse.From(options.Value.Password)))
            .AllowAnonymous()
            .WithName("PasswordPolicy");

        return endpoints;
    }

    /// <summary>Null when the route may answer; otherwise the envelope to return instead.</summary>
    private static IResult? Deny(HttpContext http, AuthOptions options, string route, bool enabled) =>
        LegacyTokenPolicy.Evaluate(enabled, route, options,
            http.Request.Headers[options.LegacyTokenHeaderName].ToString())?.ToApiResult();

    /// <summary>The principal a token was minted for, read from its own claims rather than the body.</summary>
    private static Guid SubjectOf(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(OptimaFyClaims.Subject)?.Value, out var subject)
            ? subject
            : Guid.Empty;

    /// <summary>
    /// <c>Internal</c> when the claim is missing, matching how the rest of the platform reads an older
    /// token; the denylist row is keyed by the pair either way.
    /// </summary>
    private static UserType UserTypeOf(ClaimsPrincipal principal) =>
        Enum.TryParse<UserType>(principal.FindFirst(OptimaFyClaims.UserType)?.Value, true, out var userType)
            ? userType
            : UserType.Internal;

    /// <summary>
    /// The token's own <c>exp</c>, so a denylist row dies when the token it kills would have died anyway.
    /// </summary>
    private static DateTimeOffset? ExpiryOf(ClaimsPrincipal principal) =>
        long.TryParse(
            principal.FindFirst("exp")?.Value,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
}
