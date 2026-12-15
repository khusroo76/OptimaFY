using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.NotificationEngine.Application;
using OptimaFY.NotificationEngine.Domain;

namespace OptimaFY.NotificationEngine.Endpoints;

/// <summary>Body of the internal "send this" endpoint: the same shape as the Kafka command.</summary>
public sealed record SendNotificationRequest(
    Guid? CaseId,
    string? RecipientId,
    string Recipient,
    string TemplateKey,
    Dictionary<string, string?>? Data = null,
    string? Locale = null,
    string? Subject = null,
    string? Body = null,
    byte Channel = (byte)NotificationChannel.Email);

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapMessages(endpoints);
        MapTemplates(endpoints);

        return endpoints;
    }

    private static void MapMessages(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/notifications").WithTags("Notifications");

        // Producer-facing entry point: name the type, supply the data, the engine owns the wording.
        group.MapPost("/", (
                SendNotificationRequest request,
                NotificationService service,
                CancellationToken cancellationToken) =>
                service.SendAsync(
                    new NotificationRequestCommand(
                        request.CaseId,
                        request.RecipientId,
                        request.Recipient,
                        (NotificationChannel)request.Channel,
                        request.TemplateKey,
                        request.Data,
                        request.Locale,
                        request.Subject,
                        request.Body),
                    cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.InternalService);

        group.MapGet("/{notificationId:guid}", (
                Guid notificationId,
                NotificationService service,
                CancellationToken cancellationToken) =>
                service.GetAsync(notificationId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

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

        // Machine-to-machine: the applicant portal reads one recipient's notification history.
        endpoints.MapGet("/internal/notifications/by-recipient", async (
                string? recipient,
                NotificationService service,
                CancellationToken cancellationToken) =>
                string.IsNullOrWhiteSpace(recipient)
                    ? Results.BadRequest()
                    : Results.Ok(await service.ListForRecipientAsync(recipient, 100, cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithTags("Internal")
            .WithName("InternalListNotificationsByRecipient");
    }

    private static void MapTemplates(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/notification-templates").WithTags("Notification Templates");

        group.MapGet("/", async (
                string? key,
                NotificationChannel? channel,
                bool? includeInactive,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListAsync(
                    key, channel, includeInactive ?? false, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        group.MapGet("/{templateId:guid}", (
                Guid templateId,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                service.GetAsync(templateId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

        // Wording is configuration: only an administrator may change what applicants read.
        group.MapPost("/", (
                NotificationTemplateInput input,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                service.CreateAsync(input, cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.Administrator);

        group.MapPut("/{templateId:guid}", (
                Guid templateId,
                NotificationTemplateInput input,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                service.UpdateAsync(templateId, input, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Administrator);

        group.MapPost("/{templateId:guid}/activate", (
                Guid templateId,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                service.SetActiveAsync(templateId, true, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Administrator);

        group.MapPost("/{templateId:guid}/deactivate", (
                Guid templateId,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                service.SetActiveAsync(templateId, false, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Administrator);

        // Preview renders the stored template with sample data; nothing is persisted or sent.
        group.MapPost("/{templateKey}/preview", (
                string templateKey,
                NotificationPreviewBody body,
                NotificationTemplateService service,
                CancellationToken cancellationToken) =>
                service.PreviewAsync(
                    new NotificationPreviewRequest(templateKey, body.Channel, body.Locale, body.Data),
                    cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);
    }
}

/// <summary>Sample data for a template preview; the key comes from the route.</summary>
public sealed record NotificationPreviewBody(
    NotificationChannel Channel = NotificationChannel.Email,
    string? Locale = null,
    Dictionary<string, string?>? Data = null);
