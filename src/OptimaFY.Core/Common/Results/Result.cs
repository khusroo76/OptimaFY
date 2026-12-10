namespace OptimaFY.Core.Common.Results;

/// <summary>
/// A domain/application error. <see cref="Code"/> is a stable machine readable token
/// (see <see cref="Errors.ErrorCodes"/>) that the API envelope exposes to clients.
/// </summary>
public sealed record AppError(
    string Code,
    string Message,
    IReadOnlyDictionary<string, string[]>? ValidationErrors = null)
{
    /// <summary>
    /// One code per entry in <see cref="ValidationErrors"/>, in the same order, for a route whose contract
    /// names the failing rule (<c>password_too_short</c>) instead of the generic <c>validation_failed</c>.
    /// Null means every entry answers with <see cref="Code"/>.
    /// </summary>
    public IReadOnlyList<string>? FieldCodes { get; init; }

    public static AppError Create(string code, string message) => new(code, message);

    /// <summary>A policy refusal: one message and one rule code per unmet rule, for a single field.</summary>
    public static AppError Rules(
        string code,
        string message,
        string field,
        IReadOnlyList<(string Code, string Message)> rules) =>
        new(code, message, new Dictionary<string, string[]> { [field] = rules.Select(rule => rule.Message).ToArray() })
        {
            FieldCodes = rules.Select(rule => rule.Code).ToArray(),
        };

    public static AppError Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new(Errors.ErrorCodes.ValidationFailed, "One or more validation errors occurred.", errors);

    public static AppError Validation(string field, string message) =>
        Validation(new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>Outcome of an operation that has no return value.</summary>
public class Result
{
    protected Result(bool isSuccess, AppError? error)
    {
        if (isSuccess && error is not null)
        {
            throw new InvalidOperationException("A successful result cannot carry an error.");
        }

        if (!isSuccess && error is null)
        {
            throw new InvalidOperationException("A failed result must carry an error.");
        }

        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public AppError? Error { get; }

    public static Result Ok() => new(true, null);

    public static Result Fail(AppError error) => new(false, error);

    public static Result Fail(string code, string message) => new(false, AppError.Create(code, message));

    public static Result<T> Ok<T>(T value) => Result<T>.Ok(value);

    public static Result<T> Fail<T>(AppError error) => Result<T>.Fail(error);
}

/// <summary>Outcome of an operation that returns a value.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(bool isSuccess, AppError? error, T? value) : base(isSuccess, error) => _value = value;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("The value of a failed result cannot be accessed.");

    public static Result<T> Ok(T value) => new(true, null, value);

    public static new Result<T> Fail(AppError error) => new(false, error, default);

    public static new Result<T> Fail(string code, string message) => new(false, AppError.Create(code, message), default);

    public static implicit operator Result<T>(T value) => Ok(value);

    public TResult Match<TResult>(Func<T, TResult> onSuccess, Func<AppError, TResult> onFailure) =>
        IsSuccess ? onSuccess(Value) : onFailure(Error!);
}
