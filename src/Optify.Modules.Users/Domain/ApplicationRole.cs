using Microsoft.AspNetCore.Identity;

namespace Optify.Modules.Users.Domain;

/// <summary>
/// Application role extending Identity's base role.
/// </summary>
public class ApplicationRole : IdentityRole
{
    /// <summary>Gets or sets the human-readable description of the role's purpose.</summary>
    public string? Description { get; set; }
}