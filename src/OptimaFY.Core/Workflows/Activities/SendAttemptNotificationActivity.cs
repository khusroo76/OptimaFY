using System.Globalization;
using System.Net.Http.Json;
using Elsa.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Domain.Insufficiency;

namespace OptimaFY.Core.Workflows.Activities;

/// <summary>
/// Asks NotificationEngine to issue one contact attempt. A real HTTP side effect (no direct
/// coupling to the notification database) executed inside the durable workflow.
/// </summary>
public sealed class SendAttemptNotificationActivity : CodeActivity
{
    /// <summary>NotificationEngine base address; bound from configuration by the host.</summary>
    public string Endpoint { get; set; } = string.Empty;

    public string InternalApiKey { get; set; } = string.Empty;

    public int AttemptNumber { get; set; } = 1;

    protected override void Execute(ActivityExecutionContext context)
    {
        var caseId = Input(context, "caseId");
        var reference = Input(context, "referenceNumber") ?? string.Empty;
        var recipient = Input(context, "applicantEmail") ?? "applicant@example.com";

        if (string.IsNullOrWhiteSpace(Endpoint) || string.IsNullOrWhiteSpace(caseId))
        {
            return;
        }

        var plan = InsufficiencyPlan.For(AttemptNumber);

        // AttemptChannel mirrors NotificationChannel for email, SMS and WhatsApp; a call has no transport of
        // its own, so a call attempt is announced by email with the channel named in the text.
        var channel = plan.Channel switch
        {
            AttemptChannel.Sms => (byte)2,
            AttemptChannel.WhatsApp => (byte)4,
            _ => (byte)1,
        };

        var factory = context.WorkflowExecutionContext.GetRequiredService<IHttpClientFactory>();
        var logger = context.WorkflowExecutionContext
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger<SendAttemptNotificationActivity>();

        using var client = factory.CreateClient("optimafy-workflows");

        if (!string.IsNullOrWhiteSpace(InternalApiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Api-Key", InternalApiKey);
        }

        // The engine owns the wording; this activity only names the type and supplies the facts.
        var command = new
        {
            caseId,
            recipient,
            templateKey = $"insufficiency.attempt-{AttemptNumber}",
            channel,
            data = new Dictionary<string, string?>
            {
                ["referenceNumber"] = reference,
                ["applicantName"] = Input(context, "applicantName"),
                ["missingItems"] = Input(context, "missingItems"),
                ["dueAt"] = Input(context, "dueAt"),
                ["attemptNumber"] = AttemptNumber.ToString(CultureInfo.InvariantCulture),
                ["contactChannel"] = plan.Channel.ToString(),
            },
        };

        try
        {
            var response = client.PostAsJsonAsync($"{Endpoint.TrimEnd('/')}/api/notifications", command)
                .GetAwaiter()
                .GetResult();

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Attempt {Attempt} notification for case {CaseId} returned {Status}",
                    AttemptNumber, caseId, (int)response.StatusCode);
            }
        }
        catch (Exception exception)
        {
            // The attempt record lives in InsuffEngine; a notification failure must not abort the plan.
            logger.LogWarning(exception, "Attempt {Attempt} notification for case {CaseId} failed",
                AttemptNumber, caseId);
        }
    }

    /// <summary>Reads a workflow input defensively: definitions may be started without it.</summary>
    private static string? Input(ActivityExecutionContext context, string name) =>
        context.WorkflowInput.TryGetValue(name, out var value) ? value?.ToString() : null;
}
