using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;

namespace OptimaFY.OptimumCore.Endpoints;

/// <summary>
/// Service-to-service reads. These are the surfaces the 5a split exposes, plus the KAM scoping answer
/// CaseEngine needs.
/// <para>
/// Unlike <c>/api/agents/next</c> (a legacy contract the gateway also calls), these routes carry the
/// DTO directly rather than the <c>ApiResponse</c> envelope: they have exactly one consumer, and a
/// machine caller should not have to unwrap a wrapper meant for a browser.
/// </para>
/// </summary>
public static class InternalEndpoints
{
    public static IEndpointRouteBuilder MapInternalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var internalApi = endpoints.MapGroup("/internal").WithTags("Internal");

        internalApi.MapGet("/clients/{clientId:guid}/caseflow", async (
                Guid clientId,
                ClientConfigurationReader reader,
                CancellationToken cancellationToken) =>
                Respond(await reader.GetCaseflowForClientAsync(clientId, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("InternalGetClientCaseflow");

        // Keyed by code because a case carries CaseFile.CustomerId, not a client GUID.
        internalApi.MapGet("/clients/by-code/{clientCode}/caseflow", async (
                string clientCode,
                ClientConfigurationReader reader,
                CancellationToken cancellationToken) =>
                Respond(await reader.GetCaseflowForClientCodeAsync(clientCode, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("InternalGetClientCaseflowByCode");

        // The KAM scoping answer: the codes of the clients this account manager owns. An empty array
        // means "no clients", and the caller must treat that as "see nothing", never "see everything".
        internalApi.MapGet("/clients/kam/{agentId:guid}/codes", async (
                Guid agentId,
                ClientDirectory directory,
                CancellationToken cancellationToken) =>
                Results.Ok(await directory.ClientCodesForKamAsync(agentId, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("InternalGetKamClientCodes");

        internalApi.MapGet("/workflow-definitions/{definitionId}/{version:int}", async (
                string definitionId,
                int version,
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                Respond(await catalogue.GetVersionAsync(definitionId, version, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("InternalGetWorkflowVersion");

        // Fingerprints only: a boot-time drift check must not drag every workflow body over the wire.
        internalApi.MapGet("/workflow-manifest", async (
                WorkflowDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                Results.Ok(await catalogue.ManifestAsync(cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("InternalWorkflowManifest");

        internalApi.MapGet("/check-manifest", async (
                CheckDefinitionCatalog catalogue,
                CancellationToken cancellationToken) =>
                Results.Ok(await catalogue.ManifestAsync(cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("InternalCheckManifest");

        return endpoints;
    }

    private static IResult Respond<T>(Result<T> result) => result.Match(
        value => Results.Ok(value),
        error => Results.Problem(
            detail: error.Message,
            statusCode: ErrorCodes.ToStatusCode(error.Code),
            extensions: new Dictionary<string, object?> { ["code"] = error.Code }));
}
