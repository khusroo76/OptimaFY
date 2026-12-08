using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The personal-data fields every case for this client must carry (decision 12). They hang off the client,
/// not off a check, so this is its own route group with its own grant.
/// </summary>
public static class V1ClientPersonalDataEndpoints
{
    public static IEndpointRouteBuilder MapV1ClientPersonalDataEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var fields = endpoints.MapGroup("/api/v1/core/clients/{clientId:guid}/personal-data")
            .WithTags("Client personal data (v1)");

        fields.MapGet("/", async (
                Guid clientId,
                bool? includeRetired,
                ClientPersonalDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListAsync(clientId, includeRetired == true, cancellationToken)).Match(
                    value => V1Response.Ok(value),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.ClientsRead)
            .WithName("V1ListClientPersonalData");

        fields.MapPost("/", async (
                Guid clientId,
                AddPersonalDataFieldRequest request,
                ClientPersonalDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AddAsync(clientId, request, cancellationToken)).Match(
                    value => V1Response.Created(
                        value, $"Field {value.FieldCode} added at v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.PersonalDataWrite)
            .WithName("V1AddClientPersonalData");

        fields.MapPut("/{fieldId:guid}", async (
                Guid clientId,
                Guid fieldId,
                UpdatePersonalDataFieldRequest request,
                ClientPersonalDataAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateAsync(clientId, fieldId, request, cancellationToken)).Match(
                    value => V1Response.Ok(
                        value, $"Field {value.FieldCode} revised to v{value.Version}."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.PersonalDataWrite)
            .WithName("V1UpdateClientPersonalData");

        fields.MapDelete("/{fieldId:guid}", async (
                Guid clientId,
                Guid fieldId,
                ClientPersonalDataAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var retired = await admin.RetireAsync(clientId, fieldId, cancellationToken);

                return retired.IsSuccess
                    ? V1Response.Ok(new { fieldId, status = "Retired" }, "Field retired.")
                    : V1Response.Fail(retired.Error!);
            })
            .RequirePermission(Permissions.PersonalDataWrite)
            .WithName("V1RetireClientPersonalData");

        return endpoints;
    }
}
