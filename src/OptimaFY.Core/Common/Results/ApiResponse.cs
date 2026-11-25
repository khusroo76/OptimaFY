namespace OptimaFY.Core.Common.Results;

/// <summary>Envelope status, mirrors the OptimaPI/OptimaWH contracts already used by Optimum services.</summary>
public sealed record StatusDto(int Code, string Description);

public sealed record ValidationErrorDto(string Field, string Message);

/// <summary>
/// Uniform response envelope for every OptimaFY endpoint:
/// { success, status: { code, description }, validationErrors: [], value }.
/// </summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }

    public StatusDto? Status { get; init; }

    public IReadOnlyList<ValidationErrorDto>? ValidationErrors { get; init; }

    public T? Value { get; init; }

    public static ApiResponse<T> Ok(T value, int statusCode = 200) => new()
    {
        Success = true,
        Status = new StatusDto(statusCode, "OK"),
        Value = value,
    };

    public static ApiResponse<T> Fail(int statusCode, string code, string message,
        IReadOnlyDictionary<string, string[]>? validationErrors = null) => new()
    {
        Success = false,
        Status = new StatusDto(statusCode, $"{code}: {message}"),
        ValidationErrors = validationErrors?
            .SelectMany(pair => pair.Value.Select(error => new ValidationErrorDto(pair.Key, error)))
            .ToArray(),
    };
}

public static class ApiResponse
{
    public static ApiResponse<object?> Ok() => ApiResponse<object?>.Ok(null);

    public static ApiResponse<object?> Ok(object? value) => ApiResponse<object?>.Ok(value);
}
