using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>Submitted check data: a flat map of field code to JSON value.</summary>
public sealed record SubmitCheckDataRequest(Dictionary<string, JsonElement>? Data);

/// <summary>The client's payment mode: <c>B2B</c> (default) or <c>B2C</c>.</summary>
public sealed record SetClientPaymentTypeRequest(string? PaymentType);

/// <summary>
/// The item-18 business-partner switches: can a PRO register against this client, and is such a
/// registration approved on the spot. An omitted switch keeps its value.
/// </summary>
public sealed record SetClientPortalFeaturesRequest(
    bool? EnableBusinessPartners = null,
    bool? AutoApproveBusinessPartners = null);

/// <summary>
/// The client master, its configuration and the key account manager lookup - the module the SPA's
/// "Clients" section is built on.
/// <para>
/// Permissions are split so that one operator can bind a published workflow to a client
/// (<c>clients.caseflow</c>) without being able to publish a new workflow (<c>workflows.write</c>),
/// and so that moving a client between owners (<c>clients.kam</c>) is a separate grant from editing
/// its address.
/// </para>
/// </summary>
public static class V1ClientEndpoints
{
    public static IEndpointRouteBuilder MapV1ClientEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapClients(endpoints);
        MapKeyAccountManagers(endpoints);
        MapConfiguration(endpoints);
        MapKeywords(endpoints);
        MapReferenceCodes(endpoints);
        MapCounters(endpoints);
        MapTatAgreements(endpoints);

        return endpoints;
    }

    private static void MapClients(IEndpointRouteBuilder endpoints)
    {
        var clients = endpoints.MapGroup("/api/v1/core/clients").WithTags("Clients (v1)");

        clients.MapGet("/", async (
                string? search,
                Guid? kamAgentId,
                string? status,
                string? serviceProvider,
                string? serviceType,
                string? paymentGateway,
                string? smsGateway,
                string? authenticationMethod,
                bool? enableBusinessPartners,
                bool? autoApproveBusinessPartners,
                bool? enableReferenceBasedRegistration,
                bool? enableFeedback,
                string? sort,
                string? direction,
                int? pageNumber,
                int? pageSize,
                ClientDirectory directory,
                CancellationToken cancellationToken) =>
            {
                var page = await directory.ListAsync(
                    new ClientQuery(
                        search,
                        kamAgentId,
                        status,
                        serviceProvider,
                        serviceType,
                        paymentGateway,
                        smsGateway,
                        authenticationMethod,
                        enableBusinessPartners,
                        autoApproveBusinessPartners,
                        enableReferenceBasedRegistration,
                        enableFeedback,
                        sort,
                        direction),
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClients");

        // Roadmap item 18: the same filtered and sorted list as a CSV download, unpaged.
        clients.MapGet("/export", async (
                string? search,
                Guid? kamAgentId,
                string? status,
                string? serviceProvider,
                string? serviceType,
                string? paymentGateway,
                string? smsGateway,
                string? authenticationMethod,
                bool? enableBusinessPartners,
                bool? autoApproveBusinessPartners,
                bool? enableReferenceBasedRegistration,
                bool? enableFeedback,
                string? sort,
                string? direction,
                ClientDirectory directory,
                CancellationToken cancellationToken) =>
            {
                var rows = await directory.ExportAsync(
                    new ClientQuery(
                        search,
                        kamAgentId,
                        status,
                        serviceProvider,
                        serviceType,
                        paymentGateway,
                        smsGateway,
                        authenticationMethod,
                        enableBusinessPartners,
                        autoApproveBusinessPartners,
                        enableReferenceBasedRegistration,
                        enableFeedback,
                        sort,
                        direction),
                    cancellationToken);

                return Results.File(
                    System.Text.Encoding.UTF8.GetBytes(ClientListExport.ToCsv(rows)),
                    "text/csv",
                    $"clients-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
            })
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ExportClients");

        clients.MapPost("/", async (
                CreateClientRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.CreateAsync(request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Client {created.ClientCode} created."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1CreateClient");

        clients.MapGet("/{clientId:guid}", async (
                Guid clientId,
                ClientDirectory directory,
                CancellationToken cancellationToken) =>
                (await directory.GetAsync(clientId, cancellationToken)).Match(
                    client => V1Response.Ok(client),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClient");

        clients.MapPut("/{clientId:guid}", async (
                Guid clientId,
                UpdateClientRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateAsync(clientId, request, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1UpdateClient");

        clients.MapPatch("/{clientId:guid}/activate", async (
                Guid clientId,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetActiveAsync(clientId, active: true, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client activated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsDeactivate)
            .WithName("V1ActivateClient");

        clients.MapPatch("/{clientId:guid}/deactivate", async (
                Guid clientId,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetActiveAsync(clientId, active: false, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client deactivated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsDeactivate)
            .WithName("V1DeactivateClient");

        clients.MapPut("/{clientId:guid}/country", async (
                Guid clientId,
                SetClientCountryRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetCountryAsync(clientId, request.CountryCode, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client country set."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1SetClientCountry");

        clients.MapPut("/{clientId:guid}/payment-type", async (
                Guid clientId,
                SetClientPaymentTypeRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetPaymentTypeAsync(clientId, request.PaymentType, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client payment type set."),
                    error => V1Response.Fail(error, "paymentType")))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1SetClientPaymentType");

        clients.MapPut("/{clientId:guid}/portal-features", async (
                Guid clientId,
                SetClientPortalFeaturesRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetPortalFeaturesAsync(
                    clientId, request.EnableBusinessPartners, request.AutoApproveBusinessPartners, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client portal features set."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1SetClientPortalFeatures");

        clients.MapPut("/{clientId:guid}/profile", async (
                Guid clientId,
                SetClientProfileRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.SetProfileAsync(clientId, request, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Client profile updated."),
                    error => V1Response.Fail(error, "baseUrl")))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1SetClientProfile");

        clients.MapPut("/{clientId:guid}/key-account-manager", async (
                Guid clientId,
                AssignKamRequest request,
                ClientAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AssignKamAsync(clientId, request.KamAgentId, cancellationToken)).Match(
                    client => V1Response.Ok(client, "Key account manager assigned."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsKam)
            .WithName("V1AssignClientKam");
    }

    /// <summary>
    /// The lookup the client form populates its owner picker from. It is a separate permission
    /// (<c>clients.kam</c>) because it exposes the roster filtered by role.
    /// </summary>
    private static void MapKeyAccountManagers(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/core/key-account-managers", async (
                string? search,
                bool? includeInactive,
                int? pageNumber,
                int? pageSize,
                KamDirectory kams,
                CancellationToken cancellationToken) =>
            {
                var page = await kams.ListAsync(
                    search,
                    includeInactive == true,
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return V1Response.Ok(page.ToV1Page());
            })
            .RequirePermission(Permissions.ClientsKam)
            .WithTags("Clients (v1)")
            .WithName("V1ListKeyAccountManagers");
    }

    /// <summary>
    /// What a client is configured with, plus the adopt/migrate lifecycle and the data-validation route.
    /// </summary>
    private static void MapConfiguration(IEndpointRouteBuilder endpoints)
    {
        var configuration = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}")
            .WithTags("Client configuration (v1)");

        configuration.MapGet("/configuration", async (
                Guid clientId,
                bool? includeHistory,
                ClientConfigurationReader reader,
                CancellationToken cancellationToken) =>
                (await reader.GetAsync(clientId, includeHistory == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClientConfiguration");

        configuration.MapPut("/caseflow", async (
                Guid clientId,
                AdoptCaseflowRequest request,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AdoptCaseflowAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value,
                        value.UpdateAvailable
                            ? $"Workflow bound at v{value.Version}; v{value.LatestVersion} is available."
                            : $"Workflow bound at v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsCaseflow)
            .WithName("V1AdoptClientCaseflow");

        configuration.MapPost("/checks", async (
                Guid clientId,
                AdoptCheckRequest request,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AdoptCheckAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value,
                        value.UpdateAvailable
                            ? $"Check {value.CheckCode} bound at v{value.Version}; v{value.LatestVersion} is available."
                            : $"Check {value.CheckCode} bound at v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1AdoptClientCheck");

        configuration.MapDelete("/checks/{checkCode}", async (
                Guid clientId,
                string checkCode,
                ClientConfigurationAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var retired = await admin.RetireCheckAsync(clientId, checkCode, cancellationToken);

                return retired.IsSuccess
                    ? V1Response.Ok(new { checkCode, status = "Retired" }, "Check retired.")
                    : V1Response.Fail(retired.Error!);
            })
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RetireClientCheck");

        // Validates submitted data against this client's frozen copy of the check. It answers the
        // normalised values, so the caller stores exactly what was validated.
        configuration.MapPost("/checks/{checkCode}/validate", async (
                Guid clientId,
                string checkCode,
                SubmitCheckDataRequest request,
                ClientConfigurationReader reader,
                CancellationToken cancellationToken) =>
                (await reader.ValidateCheckAsync(clientId, checkCode, request.Data, cancellationToken)).Match(
                    value => V1Response.Ok(value, "Check data is valid."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1ValidateClientCheckData");

        // The TAT agreement: what the key account manager promises this client. Reading it is part of
        // reading the client; writing it is `clients.tat`, because promising a turn-around time is a
        // commercial decision of its own.
        configuration.MapGet("/tat", async (
                Guid clientId,
                ClientTatAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.GetAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1GetClientTat");

        configuration.MapPut("/tat", async (
                Guid clientId,
                TatAgreement request,
                ClientTatAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpsertAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Ok(value, $"TAT agreement set at configuration v{value.ConfigurationVersion}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsTat)
            .WithName("V1SetClientTat");

        configuration.MapDelete("/tat", async (
                Guid clientId,
                ClientTatAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ResetAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value, "TAT agreement withdrawn; the house baseline applies."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsTat)
            .WithName("V1ResetClientTat");
    }

    /// <summary>
    /// The read the clocks make: one client code in, the agreement that measures its cases out. Machine to
    /// machine only - it carries the commercial terms of another company.
    /// </summary>
    private static void MapTatAgreements(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/core/tat-agreements/{clientCode}", async (
                string clientCode,
                ClientTatAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ResolveAsync(clientCode, cancellationToken)).Match(
                    value => Results.Ok(value),
                    error => V1Response.Fail(error)))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Client TAT (internal)")
            .WithName("ResolveClientTatAgreement");
    }

    /// <summary>
    /// The client's check vocabulary (D5). Client-scoped by construction: the client id is in the path of
    /// every route, so a keyword can never be looked up without one.
    /// </summary>
    private static void MapKeywords(IEndpointRouteBuilder endpoints)
    {
        var keywords = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/check-keywords")
            .WithTags("Client check keywords (v1)");

        keywords.MapGet("/", async (
                Guid clientId,
                CheckKeywordAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClientCheckKeywords");

        keywords.MapPost("/", async (
                Guid clientId,
                AddCheckKeywordRequest request,
                CheckKeywordAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AddAsync(clientId, request, cancellationToken)).Match(
                    created => V1Response.Created(
                        created, $"Keyword '{created.Keyword}' maps to check '{created.CheckCode}'."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1AddClientCheckKeyword");

        keywords.MapDelete("/{keyword}", async (
                Guid clientId,
                string keyword,
                CheckKeywordAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var removed = await admin.RemoveAsync(clientId, keyword, cancellationToken);

                return removed.IsSuccess
                    ? V1Response.Ok(new { keyword, status = "Removed" }, "Keyword removed.")
                    : V1Response.Fail(removed.Error!);
            })
            .RequirePermission(Permissions.ChecksWrite)
            .WithName("V1RemoveClientCheckKeyword");
    }

    /// <summary>
    /// The client's reference codes (roadmap item 18): the codes its business partners type on the registration
    /// form in place of picking the client from the list. Issuing and revoking are writes on the client, so
    /// they carry <c>clients.write</c>; the code itself is generated when the caller leaves it empty.
    /// </summary>
    private static void MapReferenceCodes(IEndpointRouteBuilder endpoints)
    {
        var codes = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/reference-codes")
            .WithTags("Client reference codes (v1)");

        codes.MapGet("/", async (
                Guid clientId,
                ClientReferenceCodeAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClientReferenceCodes");

        codes.MapPost("/", async (
                Guid clientId,
                IssueReferenceCodeRequest request,
                ClientReferenceCodeAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.IssueAsync(clientId, request, cancellationToken)).Match(
                    created => V1Response.Created(created, $"Reference code '{created.Code}' issued."),
                    error => V1Response.Fail(error, "code")))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1IssueClientReferenceCode");

        codes.MapPost("/{codeId:guid}/revoke", async (
                Guid clientId,
                Guid codeId,
                ClientReferenceCodeAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.RevokeAsync(clientId, codeId, cancellationToken)).Match(
                    revoked => V1Response.Ok(revoked, $"Reference code '{revoked.Code}' revoked."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsWrite)
            .WithName("V1RevokeClientReferenceCode");
    }

    /// <summary>
    /// The eight List-client counters (roadmap item 18): one row per client, read on the client screen above
    /// its sections. Reading them is part of reading the client.
    /// </summary>
    private static void MapCounters(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/core/clients/{clientId:guid}/counters", async (
                Guid clientId,
                ClientCounters counters,
                CancellationToken cancellationToken) =>
                (await counters.GetAsync(clientId, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithTags("Clients (v1)")
            .WithName("V1GetClientCounters");
    }
}
