namespace Optify.Shared.Results;

/// <summary>
/// A generic error response used across all endpoints (Users, Auth, etc.).
/// </summary>
public class ApiErrorResponse
{
    /// <summary>
    /// Gets or sets the status of the request.
    /// </summary>
    public required StatusDto Status { get; set; }
}

/// <summary>
/// Indicates the success or failure of an API request.
/// </summary>
public class StatusDto
{
    /// <summary>Gets or sets a value indicating whether the request was successful.</summary>
    public bool Success { get; set; }

    /// <summary>Gets or sets a human-readable message describing the result.</summary>
    public required string Message { get; set; }

    /// <summary>Gets or sets a list of structured validation errors. Null on success.</summary>
    public List<ValidationErrorDto>? Errors { get; set; }
}

/// <summary>
/// Represents a specific validation or business error returned to the client.
/// </summary>
public class ValidationErrorDto
{
    /// <summary>Gets or sets the numeric error code.</summary>
    public int Code { get; set; }

    /// <summary>Gets or sets the string representation of the error code.</summary>
    public required string CodeString { get; set; }

    /// <summary>Gets or sets the specific field that caused the error.</summary>
    public string? Field { get; set; }

    /// <summary>Gets or sets the human-readable error message.</summary>
    public required string Message { get; set; }
}