using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>Package discovery and per-check document upload/list/fetch for the applicant portal.</summary>
public static class V1ApplicantPortalEndpoints
{
    private const string Group = "/api/v1/core/applicant";

    public static IEndpointRouteBuilder MapV1ApplicantPortalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var applicant = endpoints.MapGroup(Group).WithTags("Applicant (v1)");

        applicant.MapGet("/packages", async (
                ClaimsPrincipal principal,
                ApplicantPackageCatalog packages,
                CancellationToken cancellationToken) =>
                (await packages.ListAsync(SubjectOf(principal), cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantPackages");

        applicant.MapGet("/packages/{packageCode}", async (
                string packageCode,
                ClaimsPrincipal principal,
                ApplicantPackageCatalog packages,
                CancellationToken cancellationToken) =>
                (await packages.GetAsync(SubjectOf(principal), packageCode, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantPackage");

        applicant.MapPost("/case-documents", async (
                ClaimsPrincipal principal,
                ApplicantCaseDocumentUploadRequest request,
                ApplicantCaseDocuments documents,
                CancellationToken cancellationToken) =>
                (await documents.UploadAsync(SubjectOf(principal), request, cancellationToken)).Match(
                    document => V1Response.Created(document, "Document uploaded."),
                    error => V1Response.Fail(error, "contentBase64")))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantUploadCaseDocument");

        applicant.MapGet("/case-documents", async (
                ClaimsPrincipal principal,
                string? applicationNumber,
                ApplicantCaseDocuments documents,
                CancellationToken cancellationToken) =>
                V1Response.Ok(await documents.ListAsync(
                    SubjectOf(principal), applicationNumber, cancellationToken)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantListCaseDocuments");

        applicant.MapGet("/case-documents/{documentId:guid}", async (
                Guid documentId,
                ClaimsPrincipal principal,
                ApplicantCaseDocuments documents,
                CancellationToken cancellationToken) =>
                (await documents.GetContentAsync(SubjectOf(principal), documentId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantGetCaseDocument");

        return endpoints;
    }

    internal static Guid SubjectOf(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(OptimaFyClaims.Subject)?.Value, out var subject)
            ? subject
            : Guid.Empty;
}
