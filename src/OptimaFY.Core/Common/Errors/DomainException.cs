namespace OptimaFY.Core.Common.Errors;

/// <summary>
/// Thrown when a business rule rejects the request. The middleware turns it into the standard
/// <c>ApiResponse</c> envelope using <see cref="StatusCode"/> so handlers stay free of HTTP concerns.
/// </summary>
public class DomainException : Exception
{
    public DomainException(string code, string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        StatusCode = statusCode ?? ErrorCodes.ToStatusCode(code);
    }

    public string Code { get; }

    public int StatusCode { get; }

    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; init; }

    public static DomainException NotFound(string message, string code = ErrorCodes.NotFound) =>
        new(code, message, 404);

    public static DomainException Forbidden(string message, string code = ErrorCodes.Forbidden) =>
        new(code, message, 403);

    public static DomainException Unauthorized(string message) =>
        new(ErrorCodes.Unauthorized, message, 401);

    public static DomainException Conflict(string code, string message) =>
        new(code, message, 409);

    public static DomainException Validation(string code, string message) =>
        new(code, message, 400);

    public static DomainException Validation(string field, string message, string code = ErrorCodes.ValidationFailed) =>
        new(code, message, 400)
        {
            ValidationErrors = new Dictionary<string, string[]> { [field] = [message] },
        };

    public static DomainException Unprocessable(string code, string message) =>
        new(code, message, 422);
}

/// <summary>Raised when an external dependency (OptimaQB, OptimaWH, SMTP gateway) is unavailable.</summary>
public sealed class DependencyUnavailableException : DomainException
{
    public DependencyUnavailableException(string dependency, string message, Exception? innerException = null)
        : base(ErrorCodes.DependencyUnavailable, $"{dependency}: {message}", 503, innerException)
    {
    }
}
