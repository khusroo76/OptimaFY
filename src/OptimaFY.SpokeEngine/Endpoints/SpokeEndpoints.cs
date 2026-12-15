using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.SpokeEngine.Application;

namespace OptimaFY.SpokeEngine.Endpoints;

public sealed record MlrGapRequest(string Reason);

public sealed record CompleteCheckRequest(CheckResult Result);

/// <summary>
/// Manual control over one check. Every route addresses the check by its <c>checkCode</c>, because the code
/// is the identity; the legacy <c>/{spoke}</c> routes remain as aliases that map the three-value enum onto
/// its check code, so an operator tool built before check codes keeps working.
/// </summary>
public static class SpokeEndpoints
{
    public static IEndpointRouteBuilder MapSpokeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Canonical surface: the module speaks checks, so the routes do too.
        var checks = endpoints.MapGroup("/api/checks").WithTags("Checks");
        MapCheckRoutes(checks);

        // Deprecated aliases: the pre-checks prefix with identical handlers, and the pre-check-code
        // /{spoke} routes that map the three-value enum onto its check code.
        var legacy = endpoints.MapGroup("/api/spokes").WithTags("Spoke checks");
        MapCheckRoutes(legacy);
        MapLegacySpokeRoutes(legacy);

        return endpoints;
    }

    private static void MapCheckRoutes(RouteGroupBuilder group)
    {
        group.MapGet("/case/{caseId:guid}", async (
                Guid caseId,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListAsync(caseId, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/{caseId:guid}/checks/{checkCode}/mlr-gap", (
                Guid caseId,
                string checkCode,
                MlrGapRequest request,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.RecordMlrGapAsync(caseId, checkCode, request.Reason, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/checks/{checkCode}/mlr-met", (
                Guid caseId,
                string checkCode,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.RecordMlrMetAsync(caseId, checkCode, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/checks/{checkCode}/corrections", (
                Guid caseId,
                string checkCode,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.ApplyCorrectionsAsync(caseId, checkCode, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/checks/{checkCode}/verify", (
                Guid caseId,
                string checkCode,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.VerifyAsync(caseId, checkCode, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{caseId:guid}/checks/{checkCode}/complete", (
                Guid caseId,
                string checkCode,
                CompleteCheckRequest request,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.CompleteAsync(caseId, checkCode, request.Result, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);
    }

    /// <summary>
    /// The pre-check-code surface: <c>/{spoke}</c> where spoke is Education, Employment or Certification.
    /// It resolves to the same check code the case would have dispatched, nothing more.
    /// </summary>
    private static void MapLegacySpokeRoutes(RouteGroupBuilder group)
    {
        group.MapPost("/{caseId:guid}/{spoke}/mlr-gap", (
                Guid caseId,
                SpokeType spoke,
                MlrGapRequest request,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.RecordMlrGapAsync(caseId, LegacyCode(spoke), request.Reason, cancellationToken)
                    .ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/{spoke}/mlr-met", (
                Guid caseId,
                SpokeType spoke,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.RecordMlrMetAsync(caseId, LegacyCode(spoke), cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/{spoke}/corrections", (
                Guid caseId,
                SpokeType spoke,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.ApplyCorrectionsAsync(caseId, LegacyCode(spoke), cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{caseId:guid}/{spoke}/verify", (
                Guid caseId,
                SpokeType spoke,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.VerifyAsync(caseId, LegacyCode(spoke), cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{caseId:guid}/{spoke}/complete", (
                Guid caseId,
                SpokeType spoke,
                CompleteCheckRequest request,
                SpokeCheckService service,
                CancellationToken cancellationToken) =>
                service.CompleteAsync(caseId, LegacyCode(spoke), request.Result, cancellationToken)
                    .ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);
    }

    private static string LegacyCode(SpokeType spoke) =>
        CheckFamily.FromSpokeType(spoke).ToUpperInvariant();
}
