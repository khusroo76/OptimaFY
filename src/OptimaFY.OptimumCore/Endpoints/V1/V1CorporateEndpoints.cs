using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The corporate (PRO / business-partner) portal: registration, the two-step sign-in, the corporate profile and
/// its wallet, and the public demo-request form. Everything anonymous is safe to call without a token;
/// everything else is scoped to the <c>sub</c> of the corporate token and never takes a corporate id from the
/// body, so one corporate can never read or edit another.
/// </summary>
public static class V1CorporateEndpoints
{
    public static IEndpointRouteBuilder MapV1CorporateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var corporate = endpoints.MapGroup("/api/v1/core/corporate").WithTags("Corporate (v1)");

        // Public: the clients a business partner may register against (roadmap item 18). The registration
        // form's picker reads it; the registration itself refuses any client not listed here.
        corporate.MapGet("/clients", async (CorporateDirectory directory, CancellationToken cancellationToken) =>
                V1Response.Ok(await directory.ListClientsAsync(cancellationToken)))
            .AllowAnonymous()
            .WithName("V1CorporateClients");

        corporate.MapPost("/register", async (
                CorporateRegisterRequest request,
                CorporateRegistration registration,
                CancellationToken cancellationToken) =>
                (await registration.RegisterAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Corporate {created.CorporateName} registered."),
                    error => V1Response.Fail(error, "email")))
            .AllowAnonymous()
            .WithName("V1CorporateRegister");

        corporate.MapPost("/sign-in", async (
                CorporateSignInRequest request,
                CorporateAuthentication authentication,
                CancellationToken cancellationToken) =>
                (await authentication.SignInAsync(request, cancellationToken)).Match(
                    challenge => V1Response.Ok(challenge, "A one-time code has been sent to your email."),
                    error => V1Response.Fail(error, "password")))
            .AllowAnonymous()
            .WithName("V1CorporateSignIn");

        corporate.MapPost("/verify-otp", async (
                VerifyOtpRequest request,
                CorporateAuthentication authentication,
                CancellationToken cancellationToken) =>
                (await authentication.VerifyOtpAsync(request, cancellationToken)).Match(
                    session => V1Response.Ok(session, "Authentication successful."),
                    error => V1Response.Fail(error, OtpChallenges.Field)))
            .AllowAnonymous()
            .WithName("V1CorporateVerifyOtp");

        corporate.MapPost("/password/change/request", async (
                ClaimsPrincipal principal,
                CorporatePasswordChangeRequest request,
                CorporatePasswords passwords,
                CancellationToken cancellationToken) =>
                (await passwords.RequestChangeAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    challenge => V1Response.Ok(challenge, "A one-time code has been sent to your email."),
                    error => V1Response.Fail(error, "currentPassword")))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePasswordChangeRequest");

        corporate.MapPost("/password/change/confirm", async (
                CorporatePasswordConfirmRequest request,
                CorporatePasswords passwords,
                CancellationToken cancellationToken) =>
                (await passwords.ConfirmAsync(request, cancellationToken)).Match(
                    changed => V1Response.Ok(changed, "Password changed."),
                    error => V1Response.Fail(error, OtpChallenges.Field)))
            .AllowAnonymous()
            .WithName("V1CorporatePasswordChangeConfirm");

        corporate.MapPost("/password/forgot", async (
                CorporateForgotPasswordRequest request,
                CorporatePasswords passwords,
                CancellationToken cancellationToken) =>
                (await passwords.RequestResetAsync(request, cancellationToken)).Match(
                    challenge => V1Response.Ok(challenge, "A one-time code has been sent to your email."),
                    error => V1Response.Fail(error, "email")))
            .AllowAnonymous()
            .WithName("V1CorporatePasswordForgot");

        corporate.MapPost("/demo-requests", async (
                CorporateDemoRequestRequest request,
                CorporateDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.SubmitDemoRequestAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, "Your demo request has been received."),
                    error => V1Response.Fail(error)))
            .AllowAnonymous()
            .WithName("V1CorporateSubmitDemoRequest");

        corporate.MapGet("/profile", async (
                ClaimsPrincipal principal,
                CorporateDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.GetProfileAsync(SubjectOf(principal), cancellationToken)).Match(
                    profile => V1Response.Ok(profile),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateProfile");

        corporate.MapPut("/profile", async (
                ClaimsPrincipal principal,
                CorporateProfileUpdateRequest request,
                CorporateDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.UpdateProfileAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    profile => V1Response.Ok(profile, "Corporate profile updated."),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateUpdateProfile");

        corporate.MapGet("/wallet", async (
                ClaimsPrincipal principal,
                CorporateDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.GetWalletAsync(SubjectOf(principal), cancellationToken)).Match(
                    wallet => V1Response.Ok(wallet),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateWallet");

        return endpoints;
    }

    /// <summary>The corporate user the token was minted for; never a value from the body.</summary>
    private static Guid SubjectOf(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(OptimaFyClaims.Subject)?.Value, out var subject)
            ? subject
            : Guid.Empty;
}
