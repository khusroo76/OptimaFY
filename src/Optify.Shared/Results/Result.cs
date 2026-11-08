namespace Optify.Shared.Results;

/// <summary>
/// Lightweight success/failure result without an attached value.
/// </summary>
/// <param name="IsSuccess">True when the operation succeeded.</param>
/// <param name="Error">Failure message; null on success.</param>
public readonly record struct Result(bool IsSuccess, string? Error)
{
    /// <summary>Creates a successful result.</summary>
    public static Result Ok() => new(true, null);

    /// <summary>Creates a failed result with the given message.</summary>
    /// <param name="error">Failure message.</param>
    public static Result Fail(string error) => new(false, error);
}

/// <summary>
/// Lightweight success/failure result carrying a value on success.
/// </summary>
/// <typeparam name="T">Payload type.</typeparam>
/// <param name="IsSuccess">True when the operation succeeded.</param>
/// <param name="Value">The value, present on success.</param>
/// <param name="Error">Failure message; null on success.</param>
public readonly record struct Result<T>(bool IsSuccess, T? Value, string? Error)
{
    /// <summary>Creates a successful result carrying <paramref name="value"/>.</summary>
    public static Result<T> Ok(T value) => new(true, value, null);

    /// <summary>Creates a failed result with the given message.</summary>
    public static Result<T> Fail(string error) => new(false, default, error);
}