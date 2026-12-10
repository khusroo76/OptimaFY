using Microsoft.AspNetCore.Http;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Web;

/// <summary>
/// One v1 field error. <c>field</c> is the JSON name (<c>employeeCode</c>), not the C# property name,
/// because the sign-in form red-lines inputs by that name.
/// </summary>
public sealed record V1Error(string? Field, string Code, string Message);

/// <summary>
/// The <c>/api/v1</c> envelope: <c>{ success, message, data }</c> on success and
/// <c>{ success, message, errors[] }</c> on failure. It is a different wrapper from the v0
/// <see cref="ApiResponse{T}"/> the rest of the platform answers, which is why this lives beside the
/// endpoint that speaks it rather than in OptimaFY.Core.
/// </summary>
public sealed record V1Envelope(bool Success, string Message, object? Data, IReadOnlyList<V1Error>? Errors);

public static class V1Response
{
    public static IResult Ok(object? data, string message = "OK") =>
        TypedResults.Json(new V1Envelope(true, message, data, null));

    /// <summary>A create answers 201 inside the same envelope, so the client parses one shape.</summary>
    public static IResult Created(object? data, string message = "Created") =>
        TypedResults.Json(new V1Envelope(true, message, data, null), statusCode: StatusCodes.Status201Created);

    public static IResult Fail(AppError error, string? field = null) =>
        Fail(ErrorCodes.ToStatusCode(error.Code), error.Message, BuildErrors(error, field));

    public static IResult Fail(int statusCode, string message, IReadOnlyList<V1Error> errors) =>
        TypedResults.Json(new V1Envelope(false, message, null, errors), statusCode: statusCode);

    private static V1Error[] BuildErrors(AppError error, string? field)
    {
        if (error.ValidationErrors is { Count: > 0 } validationErrors)
        {
            // A policy refusal carries one code per rule, so the form can highlight each unmet rule
            // instead of showing the same generic code five times.
            var codes = error.FieldCodes;
            var built = new List<V1Error>();

            foreach (var (property, messages) in validationErrors)
            {
                for (var index = 0; index < messages.Length; index++)
                {
                    var total = built.Count;
                    var code = codes is not null && total < codes.Count ? codes[total] : error.Code;

                    built.Add(new V1Error(ToJsonName(property), code, messages[index]));
                }
            }

            return built.ToArray();
        }

        return [new V1Error(field, error.Code, error.Message)];
    }

    private static string ToJsonName(string field) => string.IsNullOrEmpty(field)
        ? field
        : char.ToLowerInvariant(field[0]) + field[1..];
}
