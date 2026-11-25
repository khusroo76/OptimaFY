using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.NotificationEngine.Application;

namespace OptimaFY.NotificationEngine.Endpoints;

/// <summary>Body of the internal "send this" endpoint (same shape as the Kafka command).</summary>
public sealed record SendNotificationRequest(
    Guid? CaseId,
    string? RecipientId,
    string Recipient,
    string TemplateKey,
    string Subject,
    string Body,
    byte Channel = 1);

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/notifications").WithTags("Notifications");

        group.MapPost("/", (
                SendNotificationRequest request,
                NotificationService service,
                CancellationToken cancellationToken) =>
                service.SendAsync(
                    new NotificationRequestCommand(
                        request.CaseId,
                        request.RecipientId,
                        request.Recipient,
                        (Domain.NotificationChannel)request.Channel,
                        request.TemplateKey,
                        request.Subject,
                        request.Body),
                    cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.InternalService);

        group.MapGet("/case/{caseId:guid}", async (
                Guid caseId,
                NotificationService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListForCaseAsync(caseId, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        group.MapPost("/{notificationId:guid}/retry", (
                Guid notificationId,
                NotificationService service,
                CancellationToken cancellationToken) =>
                service.RetryAsync(notificationId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        return endpoints;
    }
}
