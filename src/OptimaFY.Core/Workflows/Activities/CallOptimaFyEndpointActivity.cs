using System.Net.Http.Json;
using Elsa.Workflows;
using Microsoft.Extensions.Logging;

namespace OptimaFY.Core.Workflows.Activities;

/// <summary>
/// Calls one OptimaFY endpoint as the internal service identity, substituting workflow inputs into
/// the path template ({caseId}, {insufficiencyId}). Used by the BPM definitions to trigger the
/// business transitions that are time driven instead of user driven.
/// </summary>
public sealed class CallOptimaFyEndpointActivity : CodeActivity
{
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Path template, e.g. <c>/api/cases/{caseId}/transitions/sendToCsg</c>.</summary>
    public string PathTemplate { get; set; } = string.Empty;

    public string Method { get; set; } = "POST";

    public string InternalApiKey { get; set; } = string.Empty;

    /// <summary>Optional JSON body; workflow inputs can be referenced with {name}.</summary>
    public string? BodyTemplate { get; set; }

    protected override void Execute(ActivityExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(BaseUrl) || string.IsNullOrWhiteSpace(PathTemplate))
        {
            return;
        }

        var logger = context.WorkflowExecutionContext
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger<CallOptimaFyEndpointActivity>();

        var path = Substitute(PathTemplate, context);
        var url = $"{BaseUrl.TrimEnd('/')}/{path.TrimStart('/')}";

        using var client = context.WorkflowExecutionContext
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient("optimafy-workflows");

        if (!string.IsNullOrWhiteSpace(InternalApiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Api-Key", InternalApiKey);
        }

        using var request = new HttpRequestMessage(new HttpMethod(Method), url);

        if (!string.IsNullOrWhiteSpace(BodyTemplate))
        {
            request.Content = JsonContent.Create(Substitute(BodyTemplate, context));
        }

        try
        {
            using var response = client.SendAsync(request).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                // Business rejections (409/422) mean the state already moved: log, never retry blindly.
                logger.LogWarning("Workflow call {Method} {Url} returned {Status}",
                    Method, url, (int)response.StatusCode);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Workflow call {Method} {Url} failed", Method, url);
        }
    }

    private static string Substitute(string template, ActivityExecutionContext context)
    {
        var result = template;

        foreach (var input in context.WorkflowInput)
        {
            var value = input.Value?.ToString() ?? string.Empty;
            result = result.Replace("{" + input.Key + "}", value, StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }
}
