using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The applicant portal's surface: sign-up against a published client, the MRZ scan, the two-step sign-in that
/// returns the dashboard, password change/reset through a one-time code, the profile with its case-in-progress
/// lock, and identity-document upload. Everything anonymous is safe to call without a token; everything else is
/// scoped to the <c>sub</c> of the applicant token and never takes an applicant id from the body.
/// </summary>
public static class V1ApplicantEndpoints
{
    public static IEndpointRouteBuilder MapV1ApplicantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var applicant = endpoints.MapGroup("/api/v1/core/applicant").WithTags("Applicant (v1)");

        applicant.MapGet("/clients", async (ApplicantDirectory directory, CancellationToken cancellationToken) =>
                V1Response.Ok(await directory.ListClientsAsync(cancellationToken)))
            .AllowAnonymous()
            .WithName("V1ApplicantClients");

        applicant.MapGet("/identity-document-types", async (ApplicantDirectory directory, CancellationToken cancellationToken) =>
                V1Response.Ok(await directory.ListIdentityDocumentTypesAsync(cancellationToken)))
            .AllowAnonymous()
            .WithName("V1ApplicantIdentityDocumentTypes");

        applicant.MapPost("/identity-documents/scan", async (
                MrzScanRequest request,
                ApplicantDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.ScanAsync(request, cancellationToken)).Match(
                    scan => V1Response.Ok(scan, "Document read."),
                    error => V1Response.Fail(error, "contentBase64")))
            .AllowAnonymous()
            .WithName("V1ApplicantScanIdentityDocument");

        applicant.MapPost("/register", async (
                ApplicantRegisterRequest request,
                ApplicantRegistration registration,
                CancellationToken cancellationToken) =>
                (await registration.RegisterAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Applicant {created.Email} registered."),
                    error => V1Response.Fail(error)))
            .AllowAnonymous()
            .WithName("V1ApplicantRegister");

        applicant.MapPost("/sign-in", async (
                ApplicantSignInRequest request,
                ApplicantAuthentication authentication,
                CancellationToken cancellationToken) =>
                (await authentication.SignInAsync(request, cancellationToken)).Match(
                    challenge => V1Response.Ok(challenge, "A one-time code has been sent to your email."),
                    error => V1Response.Fail(error, "password")))
            .AllowAnonymous()
            .WithName("V1ApplicantSignIn");

        applicant.MapPost("/verify-otp", async (
                VerifyOtpRequest request,
                ApplicantAuthentication authentication,
                CancellationToken cancellationToken) =>
                (await authentication.VerifyOtpAsync(request, cancellationToken)).Match(
                    session => V1Response.Ok(session, "Authentication successful."),
                    error => V1Response.Fail(error, OtpChallenges.Field)))
            .AllowAnonymous()
            .WithName("V1ApplicantVerifyOtp");

        applicant.MapPost("/password/change/request", async (
                ClaimsPrincipal principal,
                ApplicantPasswordChangeRequest request,
                ApplicantPasswords passwords,
                CancellationToken cancellationToken) =>
                (await passwords.RequestChangeAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    challenge => V1Response.Ok(challenge, "A one-time code has been sent to your email."),
                    error => V1Response.Fail(error, "currentPassword")))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantPasswordChangeRequest");

        applicant.MapPost("/password/change/confirm", async (
                ApplicantPasswordConfirmRequest request,
                ApplicantPasswords passwords,
                CancellationToken cancellationToken) =>
                (await passwords.ConfirmAsync(request, cancellationToken)).Match(
                    changed => V1Response.Ok(changed, "Password changed."),
                    error => V1Response.Fail(error, OtpChallenges.Field)))
            .AllowAnonymous()
            .WithName("V1ApplicantPasswordChangeConfirm");

        applicant.MapPost("/password/forgot", async (
                ApplicantForgotPasswordRequest request,
                ApplicantPasswords passwords,
                CancellationToken cancellationToken) =>
                (await passwords.RequestResetAsync(request, cancellationToken)).Match(
                    challenge => V1Response.Ok(challenge, "A one-time code has been sent to your email."),
                    error => V1Response.Fail(error, "email")))
            .AllowAnonymous()
            .WithName("V1ApplicantPasswordForgot");

        applicant.MapGet("/profile", async (
                ClaimsPrincipal principal,
                ApplicantProfiles profiles,
                CancellationToken cancellationToken) =>
                (await profiles.GetAsync(SubjectOf(principal), cancellationToken)).Match(
                    profile => V1Response.Ok(profile),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantProfile");

        applicant.MapPut("/profile", async (
                ClaimsPrincipal principal,
                ApplicantProfileUpdateRequest request,
                ApplicantProfiles profiles,
                CancellationToken cancellationToken) =>
                (await profiles.UpdateAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    profile => V1Response.Ok(profile, "Profile updated."),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantUpdateProfile");

        applicant.MapPost("/identity-documents", async (
                ClaimsPrincipal principal,
                ApplicantDocumentUploadRequest request,
                ApplicantDocuments documents,
                CancellationToken cancellationToken) =>
                (await documents.UploadAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    document => V1Response.Created(document, "Identity document uploaded."),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantUploadIdentityDocument");

        applicant.MapGet("/dashboard", async (
                ClaimsPrincipal principal,
                ApplicantProfiles profiles,
                CancellationToken cancellationToken) =>
                (await profiles.GetDashboardAsync(SubjectOf(principal), cancellationToken)).Match(
                    dashboard => V1Response.Ok(dashboard),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantDashboard");

        endpoints.MapV1ApplicantPortalEndpoints();
        endpoints.MapV1ApplicantDraftEndpoints();
        endpoints.MapV1ApplicantCaseEndpoints();

        return endpoints;
    }

    /// <summary>The applicant the token was minted for; never a value from the body.</summary>
    private static Guid SubjectOf(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(OptimaFyClaims.Subject)?.Value, out var subject)
            ? subject
            : Guid.Empty;
}
