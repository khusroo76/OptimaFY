using Microsoft.AspNetCore.Identity;

namespace Optify.Modules.Users.Domain;

/// <summary>
/// Defines the boundary of the user based on the enterprise architecture.
/// External users access via the public BFF; Internal users access via the isolated VPN.
/// </summary>
public enum UserType
{
    /// <summary>Public Applicant or Corporate Client.</summary>
    External = 1,

    /// <summary>Optify Staff, Verifier, QA, or Executive.</summary>
    Internal = 2
}

/// <summary>
/// Application user extending ASP.NET Core Identity's base user.
/// Contains additional fields for enterprise access control and client isolation.
/// </summary>
public class ApplicationUser : IdentityUser
{
    /// <summary>Gets or sets the English display name.</summary>
    public string? DisplayNameEn { get; set; }

    /// <summary>Gets or sets the Arabic display name.</summary>
    public string? DisplayNameAr { get; set; }

    /// <summary>
    /// Gets or sets the Regulatory body, Corporate entity, or Client ID this user belongs to.
    /// Used for row-level data isolation.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Gets or sets the user type (Internal or External).
    /// </summary>
    public UserType UserType { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user account is active.
    /// Inactive users cannot log in.
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the creation timestamp (UTC).</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Gets or sets a value indicating whether the user must change their password on the next login.
    /// Set to true when an Admin creates the user or resets their password.
    /// </summary>
    public bool MustChangePassword { get; set; }
}