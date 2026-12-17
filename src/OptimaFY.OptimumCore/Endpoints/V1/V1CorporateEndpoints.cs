using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Domain;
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

        // The feedback form (roadmap item 18): a portal user rates the client its corporate is bound to. The
        // client's EnableFeedback switch decides whether the form is open; the rows feed the client's counter.
        corporate.MapPost("/feedback", async (
                ClaimsPrincipal principal,
                CorporateFeedbackRequest request,
                CorporateFeedback feedback,
                CancellationToken cancellationToken) =>
                (await feedback.SubmitAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    submitted => V1Response.Created(submitted, "Thank you for the feedback."),
                    error => V1Response.Fail(error, "rating")))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateSubmitFeedback");

        MapPortalUsers(corporate);
        MapCases(corporate);
        MapBilling(corporate);

        return endpoints;
    }

    /// <summary>
    /// The Finance dashboard and the invoices (roadmap item 19, slice 7), gated on <c>view_billing</c>: the
    /// summary, the invoice list and one invoice with its lines. Invoices are records only.
    /// </summary>
    private static void MapBilling(RouteGroupBuilder corporate)
    {
        corporate.MapGet("/billing/summary", async (
                ClaimsPrincipal principal,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
                (await billing.SummaryAsync(SubjectOf(principal), cancellationToken)).Match(
                    summary => V1Response.Ok(summary),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateBillingSummary");

        corporate.MapGet("/invoices", async (
                ClaimsPrincipal principal,
                string? status,
                int? pageNumber,
                int? pageSize,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
            {
                var page = V1Paging.Normalise(pageNumber, pageSize);

                return (await billing.ListInvoicesAsync(
                    SubjectOf(principal), status, page, cancellationToken)).Match(
                    result => V1Response.Ok(result.ToV1Page()),
                    error => V1Response.Fail(error, "status"));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateInvoices");

        corporate.MapGet("/invoices/{invoiceId:guid}", async (
                ClaimsPrincipal principal,
                Guid invoiceId,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
                (await billing.GetInvoiceAsync(SubjectOf(principal), invoiceId, cancellationToken)).Match(
                    invoice => V1Response.Ok(invoice),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateInvoice");
    }

    /// <summary>
    /// The B2B case surface (roadmap item 19, slice 5): the packages of the corporate's client, the
    /// submission on behalf of an applicant, the case dashboard and one case view. Every handler scopes to
    /// the token's corporate - the corporate id never comes from the body - and the service runs the trade
    /// gate (<c>create_case</c> for a submission, an Active corporate for the reads).
    /// </summary>
    private static void MapCases(RouteGroupBuilder corporate)
    {
        corporate.MapGet("/packages", async (
                ClaimsPrincipal principal,
                CorporateGate gate,
                ApplicantPackageCatalog catalog,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), cancellationToken: cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                if (context.Value.Corporate.ClientId is not { } clientId)
                {
                    return V1Response.Fail(AppError.Create(
                        ErrorCodes.CorporateClientMissing,
                        "The corporate is not bound to a client yet, so it has no packages."));
                }

                return (await catalog.ListForClientAsync(clientId, cancellationToken)).Match(
                    packages => V1Response.Ok(packages),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePackages");

        corporate.MapGet("/packages/{packageCode}", async (
                ClaimsPrincipal principal,
                string packageCode,
                CorporateGate gate,
                ApplicantPackageCatalog catalog,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), cancellationToken: cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                if (context.Value.Corporate.ClientId is not { } clientId)
                {
                    return V1Response.Fail(AppError.Create(
                        ErrorCodes.CorporateClientMissing,
                        "The corporate is not bound to a client yet, so it has no packages."));
                }

                return (await catalog.GetForClientAsync(clientId, packageCode, cancellationToken)).Match(
                    package => V1Response.Ok(package),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePackage");

        corporate.MapPost("/cases", async (
                ClaimsPrincipal principal,
                CorporateCaseSubmitRequest request,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
                (await cases.SubmitAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    submitted => submitted.Case is { } created
                        ? V1Response.Created(submitted, $"Case {created.ReferenceNumber} submitted.")
                        : V1Response.Ok(submitted, "Submission held until the payment reference is recorded."),
                    error => V1Response.Fail(error, "applicantName")))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateSubmitCase");

        corporate.MapGet("/cases", async (
                ClaimsPrincipal principal,
                string? status,
                string? keyword,
                DateTimeOffset? from,
                DateTimeOffset? to,
                int? pageNumber,
                int? pageSize,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
            {
                var page = V1Paging.Normalise(pageNumber, pageSize);

                return (await cases.ListAsync(
                    SubjectOf(principal),
                    new CorporateCaseQuery(status, keyword, from, to, page.Page, page.PageSize),
                    cancellationToken)).Match(
                    list => V1Response.Ok(list),
                    error => V1Response.Fail(error, "status"));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateCases");

        corporate.MapGet("/cases/{referenceNumber}", async (
                ClaimsPrincipal principal,
                string referenceNumber,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
                (await cases.GetAsync(SubjectOf(principal), referenceNumber, cancellationToken)).Match(
                    detail => V1Response.Ok(detail),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateCase");

        // Slice 10: attaches a document to an open insufficiency of a corporate case, on the applicant's behalf.
        corporate.MapPost("/cases/{referenceNumber}/insufficiencies/{checkCode}/documents", async (
                ClaimsPrincipal principal,
                string referenceNumber,
                string checkCode,
                ApplicantCaseDocumentUploadRequest request,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
                (await cases.UploadInsufficiencyDocumentAsync(
                    SubjectOf(principal), referenceNumber, checkCode, request, cancellationToken)).Match(
                    document => V1Response.Created(document, "Document uploaded."),
                    error => V1Response.Fail(error, "contentBase64")))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateUploadInsufficiencyDocument");

        // Slice 10: the signed-in corporate user's own notification history, mirroring the applicant portal's.
        corporate.MapGet("/notifications", async (
                ClaimsPrincipal principal,
                CorporateInbox inbox,
                CancellationToken cancellationToken) =>
                (await inbox.ListAsync(SubjectOf(principal), cancellationToken)).Match(
                    notifications => V1Response.Ok(notifications),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateNotifications");

        // Slice 6: releases a held pay-on-submit submission once the payment reference is recorded.
        corporate.MapPost("/submissions/{submissionId:guid}/payment", async (
                ClaimsPrincipal principal,
                Guid submissionId,
                CorporateSubmissionPaymentRequest request,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
                (await cases.PayAsync(SubjectOf(principal), submissionId, request, cancellationToken)).Match(
                    submitted => V1Response.Ok(submitted, "Payment recorded and the case released."),
                    error => V1Response.Fail(error, "paymentReference")))
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporateSubmissionPayment");
    }

    /// <summary>
    /// The corporate's own users (roadmap item 19, slice 4): the same member surface the IMS has, scoped to
    /// the token's corporate and gated on <c>manage_users</c>. The corporate id never comes from the body, so
    /// one corporate can never read or edit another's users; a pending corporate is refused the trade gate.
    /// </summary>
    private static void MapPortalUsers(RouteGroupBuilder corporate)
    {
        corporate.MapGet("/users", async (
                ClaimsPrincipal principal,
                CorporateGate gate,
                CorporateMembers members,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), CorporatePermission.ManageUsers, cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                return (await members.ListAsync(context.Value.Corporate.Id, cancellationToken)).Match(
                    users => V1Response.Ok(users),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePortalUsers");

        corporate.MapPost("/users", async (
                ClaimsPrincipal principal,
                CorporateMemberRequest request,
                CorporateGate gate,
                CorporateMembers members,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), CorporatePermission.ManageUsers, cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                return (await members.AddAsync(context.Value.Corporate.Id, request, cancellationToken)).Match(
                    member => V1Response.Created(member, $"Corporate user {member.Email} invited."),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePortalAddUser");

        corporate.MapPut("/users/{proId:guid}", async (
                ClaimsPrincipal principal,
                Guid proId,
                CorporateMemberUpdateRequest request,
                CorporateGate gate,
                CorporateMembers members,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), CorporatePermission.ManageUsers, cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                return (await members.UpdateAsync(
                    context.Value.Corporate.Id, proId, request, cancellationToken)).Match(
                    member => V1Response.Ok(member, "Corporate user updated."),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePortalUpdateUser");

        corporate.MapDelete("/users/{proId:guid}", async (
                ClaimsPrincipal principal,
                Guid proId,
                CorporateGate gate,
                CorporateMembers members,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), CorporatePermission.ManageUsers, cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                return (await members.RemoveAsync(
                    context.Value.Corporate.Id, proId, cancellationToken)).Match(
                    member => V1Response.Ok(member, "Corporate user removed."),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePortalRemoveUser");

        corporate.MapPost("/users/{proId:guid}/resend-invite", async (
                ClaimsPrincipal principal,
                Guid proId,
                CorporateGate gate,
                CorporateMembers members,
                CancellationToken cancellationToken) =>
            {
                var context = await gate.RequireActiveAsync(
                    SubjectOf(principal), CorporatePermission.ManageUsers, cancellationToken);

                if (context.IsFailure)
                {
                    return V1Response.Fail(context.Error!);
                }

                return (await members.ResendInviteAsync(
                    context.Value.Corporate.Id, proId, cancellationToken)).Match(
                    member => V1Response.Ok(member, "Invitation resent."),
                    error => V1Response.Fail(error));
            })
            .RequireAuthorization(Policies.Corporate)
            .WithName("V1CorporatePortalResendUserInvite");
    }

    /// <summary>The corporate user the token was minted for; never a value from the body.</summary>
    private static Guid SubjectOf(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(OptimaFyClaims.Subject)?.Value, out var subject)
            ? subject
            : Guid.Empty;
}
