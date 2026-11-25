using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace OptimaFY.Core.Web;

public static class CorrelationHeaders
{
    public const string Header = "X-Correlation-Id";

    public const string ItemKey = "optimaFy.correlationId";
}

/// <summary>Propagates the caller's correlation id (or a new one) into logs and the response.</summary>
public sealed class CorrelationIdMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[CorrelationHeaders.Header].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = context.TraceIdentifier;
        }

        context.Items[CorrelationHeaders.ItemKey] = correlationId;
        context.Response.Headers[CorrelationHeaders.Header] = correlationId;

        using (_logger.BeginScope(new Dictionary<string, object>
               {
                   ["CorrelationId"] = correlationId,
                   ["Path"] = context.Request.Path.Value ?? string.Empty,
               }))
        {
            await _next(context);
        }
    }
}

public static class CorrelationContext
{
    public static string GetCorrelationId(this HttpContext context) =>
        context.Items.TryGetValue(CorrelationHeaders.ItemKey, out var value) && value is string id
            ? id
            : context.TraceIdentifier;
}
