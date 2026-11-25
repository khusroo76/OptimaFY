using Microsoft.AspNetCore.Http;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.Core.Web;

/// <summary>
/// Bridges domain <see cref="Result"/> values to the HTTP envelope. Endpoints therefore only
/// express business outcomes; status codes stay in one place (<see cref="ErrorCodes.ToStatusCode"/>).
/// </summary>
public static class ResultExtensions
{
    public static IResult ToApiResult<T>(this Result<T> result, int successStatusCode = StatusCodes.Status200OK) =>
        result.IsSuccess
            ? TypedResults.Json(ApiResponse<T>.Ok(result.Value, successStatusCode), statusCode: successStatusCode)
            : result.Error!.ToApiResult();

    public static IResult ToApiResult(this Result result, int successStatusCode = StatusCodes.Status200OK) =>
        result.IsSuccess
            ? TypedResults.Json(ApiResponse<object?>.Ok(null, successStatusCode), statusCode: successStatusCode)
            : result.Error!.ToApiResult();

    public static IResult ToApiResult(this AppError error)
    {
        var statusCode = ErrorCodes.ToStatusCode(error.Code);
        return TypedResults.Json(
            ApiResponse<object?>.Fail(statusCode, error.Code, error.Message, error.ValidationErrors),
            statusCode: statusCode);
    }

    public static IResult ValidationProblem(this IResultExtensions _, IReadOnlyDictionary<string, string[]> errors) =>
        AppError.Validation(errors).ToApiResult();

    /// <summary>
    /// Executes an async handler and unwraps its <see cref="Result{T}"/>; exceptions are handled
    /// by <see cref="ApiExceptionMiddleware"/>.
    /// </summary>
    public static async Task<IResult> ToApiResultAsync<T>(
        this Task<Result<T>> operation,
        int successStatusCode = StatusCodes.Status200OK) =>
        (await operation).ToApiResult(successStatusCode);

    public static async Task<IResult> ToApiResultAsync(
        this Task<Result> operation,
        int successStatusCode = StatusCodes.Status200OK) =>
        (await operation).ToApiResult(successStatusCode);
}
