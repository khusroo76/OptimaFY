using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The onboarding ladder (draft -> submitted -> approved | rejected -> published), the reviewer's screen,
/// the client's own audit trail and the dashboard counters.
/// <para>
/// Each step is its own route and its own permission: authoring (<c>clients.onboarding.submit</c>),
/// deciding (<c>clients.review</c>) and releasing (<c>clients.publish</c>) are three different jobs, so
/// today's KAM bundle can hold all three without the code assuming it does.
/// </para>
/// </summary>
public static class V1OnboardingEndpoints
{
    public static IEndpointRouteBuilder MapV1OnboardingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapOnboarding(endpoints);
        MapClientAudit(endpoints);
        MapReports(endpoints);

        return endpoints;
    }

    private static void MapOnboarding(IEndpointRouteBuilder endpoints)
    {
        var onboarding = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/onboarding")
            .WithTags("Client onboarding (v1)");

        onboarding.MapGet("/", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.GetAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClientOnboarding");

        onboarding.MapPost("/submit", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SubmitAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value, $"Submitted for review at configuration v{value.ConfigurationVersion}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsOnboardingSubmit)
            .WithName("V1SubmitClientOnboarding");

        onboarding.MapPost("/approve", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ApproveAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"Approved at configuration v{value.ConfigurationVersion}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsReview)
            .WithName("V1ApproveClientOnboarding");

        onboarding.MapPost("/reject", async (
                Guid clientId,
                RejectClientRequest request,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.RejectAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, "Rejected; the author edits and resubmits."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsReview)
            .WithName("V1RejectClientOnboarding");

        onboarding.MapPost("/publish", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.PublishAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value,
                        $"Published release {value.PublicationNumber} at configuration " +
                        $"v{value.ConfigurationVersion}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsPublish)
            .WithName("V1PublishClientOnboarding");

        onboarding.MapGet("/review", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ReviewDetailsAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value,
                        value.BlockingIssues.Count == 0
                            ? "OK"
                            : $"Review blocked: {string.Join(", ", value.BlockingIssues)}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsReview)
            .WithName("V1GetClientOnboardingReview");

        onboarding.MapGet("/history", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.HistoryAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClientOnboardingHistory");

        onboarding.MapGet("/publication", async (
                Guid clientId,
                ClientOnboardingAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.PublicationAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClientPublication");
    }

    /// <summary>
    /// The client's own audit trail - filtered by client, not by actor, and readable by the key account
    /// manager. It is a different question from <c>/api/v1/audit</c>, which answers what staff did.
    /// </summary>
    private static void MapClientAudit(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/core/clients/{clientId:guid}/audit", async (
                Guid clientId,
                string? action,
                string? entityType,
                int? pageNumber,
                int? pageSize,
                ClientAuditLog audit,
                CancellationToken cancellationToken) =>
            {
                var page = await audit.ListAsync(
                    clientId,
                    new ClientAuditQuery(action, entityType),
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ClientAuditRead)
            .WithTags("Client onboarding (v1)")
            .WithName("V1ListClientAudit");
    }

    private static void MapReports(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/core/reports/onboarding", async (
                ClientReports reports,
                CancellationToken cancellationToken) =>
                V1Response.Ok(await reports.OverviewAsync(cancellationToken)))
            .RequirePermission(Permissions.ClientsReportsRead)
            .WithTags("Client onboarding (v1)")
            .WithName("V1OnboardingReport");
    }
}
