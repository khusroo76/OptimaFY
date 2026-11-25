using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.IntegrationEngine.Application;
using OptimaFY.IntegrationEngine.Clients;
using OptimaFY.IntegrationEngine.Domain;

namespace OptimaFY.IntegrationEngine.Endpoints;

public sealed record CsgWebhookRequest(Guid CaseId, string? ExternalId, string? Status);

public static class IntegrationEndpoints
{
    private const string SignatureHeader = "X-Csg-Signature";

    public static IEndpointRouteBuilder MapIntegrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/integration/csg").WithTags("CSG integration");

        group.MapGet("/", async (
                [FromQuery] HandoverStatus? status,
                HandoverService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListAsync(status, cancellationToken)))
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapGet("/{caseId:guid}", (
                Guid caseId,
                HandoverService service,
                CancellationToken cancellationToken) =>
                service.GetByCaseAsync(caseId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/{caseId:guid}/retry", (
                Guid caseId,
                HandoverService service,
                CancellationToken cancellationToken) =>
                service.RetryAsync(caseId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        // Anonymous by design: CSG cannot hold an OptimaFY token. The HMAC signature is the credential.
        group.MapPost("/webhook", WebhookAsync)
            .AllowAnonymous()
            .WithName("CsgAcknowledgedWebhook");

        return endpoints;
    }

    private static async Task<IResult> WebhookAsync(
        HttpRequest request,
        HandoverService service,
        IOptions<CsgOptions> options,
        CancellationToken cancellationToken)
    {
        var secret = options.Value.WebhookSecret;

        if (string.IsNullOrWhiteSpace(secret))
        {
            return AppError.Create(ErrorCodes.DependencyUnavailable,
                "The CSG webhook secret is not configured.").ToApiResult();
        }

        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(cancellationToken);
        var signature = request.Headers[SignatureHeader].ToString();

        if (!SignatureMatches(secret, body, signature))
        {
            return AppError.Create(ErrorCodes.InvalidSignature,
                "The CSG webhook signature is missing or invalid.").ToApiResult();
        }

        CsgWebhookRequest? payload;

        try
        {
            payload = JsonSerializer.Deserialize<CsgWebhookRequest>(body, EventSerializer.Options);
        }
        catch (JsonException)
        {
            return AppError.Create(ErrorCodes.ValidationFailed, "The webhook body is not valid JSON.")
                .ToApiResult();
        }

        if (payload is null || payload.CaseId == Guid.Empty)
        {
            return AppError.Create(ErrorCodes.ValidationFailed, "caseId is required.").ToApiResult();
        }

        return await service.AcknowledgeAsync(payload.CaseId, payload.ExternalId, cancellationToken)
            .ToApiResultAsync();
    }

    private static bool SignatureMatches(string secret, string body, string signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected.ToLowerInvariant()),
            Encoding.UTF8.GetBytes(signature.Trim().ToLowerInvariant()));
    }
}
