using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>Draft auto-save, resume, validation, acknowledgment, LOA HTML/PDF and signature.</summary>
public static class V1ApplicantDraftEndpoints
{
    public static IEndpointRouteBuilder MapV1ApplicantDraftEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var applicant = endpoints.MapGroup("/api/v1/core/applicant").WithTags("Applicant (v1)");

        applicant.MapPost("/drafts", async (
                ClaimsPrincipal principal,
                SaveApplicantDraftRequest request,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.SaveAsync(V1ApplicantPortalEndpoints.SubjectOf(principal), request, cancellationToken)).Match(
                    draft => string.IsNullOrWhiteSpace(request.DraftNumber)
                        ? V1Response.Created(draft, "Draft created.")
                        : V1Response.Ok(draft, "Draft saved."),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantSaveDraft");

        applicant.MapGet("/drafts", async (
                ClaimsPrincipal principal,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                V1Response.Ok(await drafts.ListAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), cancellationToken)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantListDrafts");

        applicant.MapGet("/drafts/{draftNumber}", async (
                string draftNumber,
                ClaimsPrincipal principal,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.GetAsync(V1ApplicantPortalEndpoints.SubjectOf(principal), draftNumber, cancellationToken)).Match(
                    draft => V1Response.Ok(draft),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantGetDraft");

        applicant.MapPost("/drafts/{draftNumber}/validate", async (
                string draftNumber,
                ClaimsPrincipal principal,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.ValidateAsync(V1ApplicantPortalEndpoints.SubjectOf(principal), draftNumber, cancellationToken)).Match(
                    result => V1Response.Ok(result),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantValidateDraft");

        applicant.MapGet("/drafts/{draftNumber}/acknowledgment", async (
                string draftNumber,
                ClaimsPrincipal principal,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.GenerateAcknowledgmentAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), draftNumber, cancellationToken)).Match(
                    acknowledgment => V1Response.Ok(acknowledgment),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantDraftAcknowledgment");

        applicant.MapGet("/drafts/{draftNumber}/loa", async (
                string draftNumber,
                ClaimsPrincipal principal,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.GetLoaHtmlAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), draftNumber, cancellationToken)).Match(
                    loa => V1Response.Ok(loa),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantLoaHtml");

        applicant.MapPost("/drafts/{draftNumber}/signature", async (
                string draftNumber,
                ClaimsPrincipal principal,
                ApplicantSignatureRequest request,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.SignAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), draftNumber, request, cancellationToken)).Match(
                    signature => V1Response.Ok(signature, "LOA signed."),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantSignLoa");

        applicant.MapGet("/drafts/{draftNumber}/loa.pdf", async (
                string draftNumber,
                ClaimsPrincipal principal,
                ApplicantDrafts drafts,
                CancellationToken cancellationToken) =>
                (await drafts.GetLoaPdfAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), draftNumber, cancellationToken)).Match(
                    pdf => V1Response.Ok(pdf),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantLoaPdf");

        return endpoints;
    }
}
