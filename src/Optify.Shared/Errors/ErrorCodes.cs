namespace Optify.Shared.Errors;

/// <summary>
/// The definitive list of numeric error codes used across the API.
/// </summary>
public enum ErrorCode
{
    // --- 1000 Series: Validation & Structural Errors ---
    /// <summary>The LOA document ID is missing or invalid.</summary>
    InvalidLoa = 1000,
    
    /// <summary>A mandatory field was not provided.</summary>
    RequiredFieldMissing = 1001,
    
    /// <summary>Neither ID Number nor Passport Number was provided.</summary>
    MissingIdentity = 1002,
    
    /// <summary>The provided document type is not recognized.</summary>
    InvalidDocumentType = 1003,

    /// <summary>The provided email address format is invalid.</summary>
    InvalidEmailFormat = 1004,

    /// <summary>The provided password does not meet complexity requirements.</summary>
    PasswordTooWeak = 1005,

    // --- 2000 Series: Business Logic Errors ---
    /// <summary>An active case already exists for this identity.</summary>
    DuplicateCase = 2000,
    
    /// <summary>A generic failure during case creation.</summary>
    BusinessError = 2001,

    /// <summary>The email address is already registered in the system.</summary>
    DuplicateEmail = 2002,

    /// <summary>The specified role does not exist.</summary>
    RoleNotFound = 2003,

    /// <summary>The requested user could not be found.</summary>
    UserNotFound = 2004,

    /// <summary>The provided credentials are invalid.</summary>
    InvalidCredentials = 2005,

    /// <summary>The user account is inactive or deactivated.</summary>
    AccountInactive = 2006,

    /// <summary>The provided One-Time Password (OTP) is invalid or expired.</summary>
    InvalidOtp = 2007,

    // --- 9000 Series: System Errors ---
    /// <summary>An unexpected internal server error occurred.</summary>
    InternalError = 9000
}

/// <summary>
/// Helper methods for working with <see cref="ErrorCode"/>.
/// </summary>
public static class ErrorCodes
{
    /// <summary>
    /// Returns the string representation of the error code (e.g., "DUPLICATE_CASE").
    /// </summary>
    /// <param name="code">The numeric error code.</param>
    /// <returns>The string code.</returns>
    public static string GetString(ErrorCode code)
    {
        return code switch
        {
            ErrorCode.InvalidLoa => "INVALID_LOA",
            ErrorCode.RequiredFieldMissing => "REQUIRED_FIELD_MISSING",
            ErrorCode.MissingIdentity => "MISSING_IDENTITY",
            ErrorCode.InvalidDocumentType => "INVALID_DOCUMENT_TYPE",
            ErrorCode.InvalidEmailFormat => "INVALID_EMAIL_FORMAT",
            ErrorCode.PasswordTooWeak => "PASSWORD_TOO_WEAK",
            ErrorCode.DuplicateCase => "DUPLICATE_CASE",
            ErrorCode.BusinessError => "BUSINESS_ERROR",
            ErrorCode.DuplicateEmail => "DUPLICATE_EMAIL",
            ErrorCode.RoleNotFound => "ROLE_NOT_FOUND",
            ErrorCode.UserNotFound => "USER_NOT_FOUND",
            ErrorCode.InvalidCredentials => "INVALID_CREDENTIALS",
            ErrorCode.AccountInactive => "ACCOUNT_INACTIVE",
            ErrorCode.InvalidOtp => "INVALID_OTP",
            ErrorCode.InternalError => "INTERNAL_ERROR",
            _ => "UNKNOWN_ERROR"
        };
    }
}