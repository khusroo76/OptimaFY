using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed class NotificationEngineOptions
{
    public const string SectionName = "NotificationEngine";

    public string? BaseUrl { get; set; }

    public string? InternalApiKey { get; set; }
}

/// <summary>Mirror of the notification engine's message row.</summary>
public sealed record ApplicantNotificationRecord(
    Guid Id,
    Guid? CaseId,
    string Recipient,
    string Channel,
    string TemplateKey,
    string? Subject,
    string Body,
    string Status,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    string? LastError)
{
    /// <summary>The applicant-facing delivery state: Sent is shown as Delivered, Failed/Abandoned as Failed.</summary>
    public string DeliveryStatus => Status switch
    {
        "Sent" => "Delivered",
        "Failed" or "Abandoned" => "Failed",
        _ => "Pending",
    };

    public static ApplicantNotificationRecord From(ApplicantNotificationRecord record) => record;
}

public interface IApplicantNotificationGateway
{
    Task<Result<IReadOnlyList<ApplicantNotificationRecord>>> ListForRecipientAsync(
        string recipient,
        CancellationToken cancellationToken = default);
}

/// <summary>Reads the applicant's notification history from the notification engine's internal surface.</summary>
public sealed class NotificationEngineApplicantNotifications : IApplicantNotificationGateway
{
    private readonly HttpClient _http;
    private readonly NotificationEngineOptions _options;
    private readonly ILogger<NotificationEngineApplicantNotifications> _logger;

    public NotificationEngineApplicantNotifications(
        HttpClient http,
        IOptions<NotificationEngineOptions> options,
        ILogger<NotificationEngineApplicantNotifications> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            _http.BaseAddress = new Uri(_options.BaseUrl, UriKind.Absolute);
        }

        if (!string.IsNullOrWhiteSpace(_options.InternalApiKey))
        {
            _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Api-Key", _options.InternalApiKey);
        }
    }

    public async Task<Result<IReadOnlyList<ApplicantNotificationRecord>>> ListForRecipientAsync(
        string recipient,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return Result<IReadOnlyList<ApplicantNotificationRecord>>.Fail(
                ErrorCodes.DependencyUnavailable, "The notification engine is not configured.");
        }

        try
        {
            using var response = await _http.GetAsync(
                $"/internal/notifications/by-recipient?recipient={Uri.EscapeDataString(recipient)}",
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<ApplicantNotificationRecord>>.Fail(
                    ErrorCodes.DependencyUnavailable,
                    $"The notification engine answered {(int)response.StatusCode}.");
            }

            var items = await response.Content.ReadFromJsonAsync<ApplicantNotificationRecord[]>(
                EventSerializer.Options, cancellationToken) ?? [];

            return Result<IReadOnlyList<ApplicantNotificationRecord>>.Ok(items);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Notification history lookup failed for {Recipient}", recipient);

            return Result<IReadOnlyList<ApplicantNotificationRecord>>.Fail(
                ErrorCodes.DependencyUnavailable, "The notification engine is not reachable.");
        }
    }
}
