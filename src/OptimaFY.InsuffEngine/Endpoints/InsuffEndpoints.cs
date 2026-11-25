using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.InsuffEngine.Application;

namespace OptimaFY.InsuffEngine.Endpoints;

public sealed record RaiseInsufficiencyRequest(
    Guid CaseId,
    string ReferenceNumber,
    InsufficiencyType Type,
    string Reason);

public sealed record RecordAttemptRequest(
    int AttemptNumber,
    AttemptOutcome Outcome,
    string? Notes = null);

public static class InsuffEndpoints
{
    public static IEndpointRouteBuilder MapInsuffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/insufficiencies").WithTags("Insufficiencies");

        group.MapGet("/case/{caseId:guid}", async (
                Guid caseId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListForCaseAsync(caseId, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        group.MapGet("/{insufficiencyId:guid}", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.GetAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/", (
                RaiseInsufficiencyRequest request,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.RaiseAsync(request.CaseId, request.ReferenceNumber, request.Type, request.Reason,
                    cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.InternalService);

        group.MapPost("/{insufficiencyId:guid}/attempts", (
                Guid insufficiencyId,
                RecordAttemptRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.RecordAttemptAsync(
                    insufficiencyId,
                    request.AttemptNumber,
                    request.Outcome,
                    currentUser.SubjectName,
                    request.Notes,
                    cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{insufficiencyId:guid}/follow-ups", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.IssueFollowUpAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{insufficiencyId:guid}/resolve", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.ResolveAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{insufficiencyId:guid}/return", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.ReturnAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Applicant);

        group.MapPost("/{insufficiencyId:guid}/expire", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.ExpireAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        return endpoints;
    }
}
