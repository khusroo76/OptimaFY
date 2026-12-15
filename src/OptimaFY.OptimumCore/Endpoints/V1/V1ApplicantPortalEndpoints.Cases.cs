using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>Case creation, case view, insufficiency upload, notification history and activity log.</summary>
public static class V1ApplicantCaseEndpoints
{
    public static IEndpointRouteBuilder MapV1ApplicantCaseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var applicant = endpoints.MapGroup("/api/v1/core/applicant").WithTags("Applicant (v1)");

        applicant.MapPost("/cases", async (
                ClaimsPrincipal principal,
                SubmitApplicantCaseRequest request,
                ApplicantCaseSubmission submission,
                CancellationToken cancellationToken) =>
                (await submission.SubmitAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), request, cancellationToken)).Match(
                    created => V1Response.Created(created, "Case created."),
                    error => V1Response.Fail(error, "payment")))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantSubmitCase");

        applicant.MapGet("/cases/{referenceNumber}", async (
                string referenceNumber,
                ClaimsPrincipal principal,
                ApplicantCaseService cases,
                CancellationToken cancellationToken) =>
                (await cases.GetCaseAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), referenceNumber, cancellationToken)).Match(
                    view => V1Response.Ok(view),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantCaseView");

        applicant.MapPost("/cases/{referenceNumber}/insufficiencies/{checkCode}/documents", async (
                string referenceNumber,
                string checkCode,
                ClaimsPrincipal principal,
                ApplicantCaseDocumentUploadRequest request,
                ApplicantCaseService cases,
                CancellationToken cancellationToken) =>
                (await cases.UploadInsufficiencyDocumentAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal),
                    referenceNumber,
                    checkCode,
                    request,
                    cancellationToken)).Match(
                    document => V1Response.Created(document, "Document uploaded."),
                    error => V1Response.Fail(error, "contentBase64")))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantUploadInsufficiencyDocument");

        applicant.MapGet("/notifications", async (
                ClaimsPrincipal principal,
                ApplicantCaseService cases,
                CancellationToken cancellationToken) =>
                (await cases.ListNotificationsAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal), cancellationToken)).Match(
                    notifications => V1Response.Ok(notifications),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantNotifications");

        applicant.MapGet("/activity", async (
                ClaimsPrincipal principal,
                int? page,
                int? pageSize,
                ApplicantCaseService cases,
                CancellationToken cancellationToken) =>
                (await cases.GetActivityAsync(
                    V1ApplicantPortalEndpoints.SubjectOf(principal),
                    page ?? 1,
                    pageSize ?? 50,
                    cancellationToken)).Match(
                    activities => V1Response.Ok(activities),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.Applicant)
            .WithName("V1ApplicantActivity");

        return endpoints;
    }
}
