using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.Core.Web;

/// <summary>
/// Converts unhandled exceptions into the standard envelope so clients never receive a bare
/// stack trace or an HTML error page. Internal details are only exposed in Development.
/// </summary>
public sealed class ApiExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ApiExceptionMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    public ApiExceptionMiddleware(
        RequestDelegate next,
        ILogger<ApiExceptionMiddleware> logger,
        IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client went away; nothing useful to write.
        }
        catch (Exception exception)
        {
            await WriteAsync(context, exception);
        }
    }

    private async Task WriteAsync(HttpContext context, Exception exception)
    {
        if (context.Response.HasStarted)
        {
            _logger.LogError(exception, "Response already started for {Path}; cannot write error envelope",
                context.Request.Path);
            return;
        }

        var (statusCode, code, message, validationErrors) = Map(exception);

        if (statusCode >= 500)
        {
            _logger.LogError(exception, "Unhandled {Code} on {Method} {Path}",
                code, context.Request.Method, context.Request.Path);
        }
        else
        {
            _logger.LogWarning("{Code} on {Method} {Path}: {Message}",
                code, context.Request.Method, context.Request.Path, exception.Message);
        }

        if (statusCode >= 500 && !_environment.IsDevelopment())
        {
            message = "An unexpected error occurred. Quote the correlation id when contacting support.";
        }
        else if (statusCode >= 500)
        {
            message = $"{message} ({exception.GetType().Name}: {exception.Message})";
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        var envelope = ApiResponse<object?>.Fail(statusCode, code, message, validationErrors);
        await context.Response.WriteAsJsonAsync(envelope, (JsonSerializerOptions?)null, "application/json", context.RequestAborted);
    }

    private static (int StatusCode, string Code, string Message, IReadOnlyDictionary<string, string[]>? Errors) Map(
        Exception exception) => exception switch
    {
        DomainException domain => (domain.StatusCode, domain.Code, domain.Message, domain.ValidationErrors),

        BadHttpRequestException badRequest => (badRequest.StatusCode <= 0 ? 400 : badRequest.StatusCode,
            ErrorCodes.ValidationFailed, badRequest.Message, null),

        JsonException json => (400, ErrorCodes.ValidationFailed, $"Malformed JSON body: {json.Message}", null),

        DbUpdateConcurrencyException => (409, ErrorCodes.Conflict,
            "The record was modified by another user. Reload and retry.", null),

        UnauthorizedAccessException => (403, ErrorCodes.Forbidden,
            "The caller is not allowed to perform this operation.", null),

        _ => (500, ErrorCodes.Unexpected, "An unexpected error occurred.", null),
    };
}
