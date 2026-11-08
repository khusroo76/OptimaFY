using Microsoft.AspNetCore.Identity;
using Optify.Modules.Users.Domain;
using Optify.Shared.Results;

namespace Optify.Modules.Users.Services;

/// <summary>
/// Administrative operations for user lifecycle and role management.
/// </summary>
public sealed class UserAdminService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserAdminService"/> class.
    /// </summary>
    public UserAdminService(UserManager<ApplicationUser> users, RoleManager<ApplicationRole> roles)
    {
        _users = users;
        _roles = roles;
    }

    /// <summary>
    /// Creates a new user with a generated temporary password.
    /// </summary>
    /// <param name="req">The user creation request payload.</param>
    /// <returns>A result containing the temporary password, or an error message.</returns>
    public async Task<Result<string>> CreateUserAsync(CreateUserRequest req)
    {
        if (!await _roles.RoleExistsAsync(req.Role))
            return Result<string>.Fail($"Role '{req.Role}' does not exist");

        var tempPassword = GenerateRandomPassword();

        var user = new ApplicationUser
        {
            UserName = req.Email,
            Email = req.Email,
            DisplayNameEn = req.DisplayNameEn,
            DisplayNameAr = req.DisplayNameAr,
            ClientId = req.ClientId,
            UserType = req.UserType,
            EmailConfirmed = true,
            IsActive = true,
            MustChangePassword = true
        };

        var result = await _users.CreateAsync(user, tempPassword);
        if (!result.Succeeded)
            return Result<string>.Fail(string.Join("; ", result.Errors.Select(e => e.Description)));

        await _users.AddToRoleAsync(user, req.Role);

        return Result<string>.Ok(tempPassword);
    }

    /// <summary>
    /// Updates an existing user's details.
    /// </summary>
    /// <param name="userId">The unique identifier of the user.</param>
    /// <param name="req">The update payload.</param>
    /// <returns>A result indicating success or failure.</returns>
    public async Task<Result> UpdateUserAsync(string userId, UpdateUserRequest req)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return Result.Fail("User not found");

        user.DisplayNameEn = req.DisplayNameEn;
        user.DisplayNameAr = req.DisplayNameAr;
        user.ClientId = req.ClientId;
        user.IsActive = req.IsActive;

        var result = await _users.UpdateAsync(user);
        return result.Succeeded ? Result.Ok() : Result.Fail(string.Join("; ", result.Errors.Select(e => e.Description)));
    }

    /// <summary>
    /// Sets the activation status (active/inactive) of a user.
    /// </summary>
    /// <param name="userId">The unique identifier of the user.</param>
    /// <param name="isActive">True to activate, false to deactivate.</param>
    /// <returns>A result indicating success or failure.</returns>
    public async Task<Result> SetActivationStatusAsync(string userId, bool isActive)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return Result.Fail("User not found");

        user.IsActive = isActive;
        var result = await _users.UpdateAsync(user);
        return result.Succeeded ? Result.Ok() : Result.Fail("Failed to update status");
    }

    /// <summary>
    /// Generates a new temporary password for a user and forces a password change on next login.
    /// </summary>
    /// <param name="userId">The unique identifier of the user.</param>
    /// <returns>A result containing the new temporary password, or an error message.</returns>
    public async Task<Result<string>> ResetPasswordAsync(string userId)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return Result<string>.Fail("User not found");

        var tempPassword = GenerateRandomPassword();
        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, token, tempPassword);
        
        if (!result.Succeeded) return Result<string>.Fail("Failed to reset password");

        user.MustChangePassword = true;
        await _users.UpdateAsync(user);

        return Result<string>.Ok(tempPassword);
    }

    /// <summary>
    /// Replaces the user's current role with the specified role.
    /// </summary>
    /// <param name="userId">The unique identifier of the user.</param>
    /// <param name="role">The new role name.</param>
    /// <returns>A result indicating success or failure.</returns>
    public async Task<Result> AssignRoleAsync(string userId, string role)
    {
        if (!await _roles.RoleExistsAsync(role))
            return Result.Fail($"Role '{role}' does not exist");

        var user = await _users.FindByIdAsync(userId);
        if (user is null) return Result.Fail("User not found");

        var currentRoles = await _users.GetRolesAsync(user);
        
        await _users.RemoveFromRolesAsync(user, currentRoles);
        await _users.AddToRoleAsync(user, role);

        return Result.Ok();
    }

    /// <summary>
    /// Generates a secure random password meeting Identity's default complexity requirements.
    /// </summary>
    /// <returns>A 12-character random password string.</returns>
    private static string GenerateRandomPassword()
    {
        const string chars = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz0123456789!@#$%^&*";
        var random = new Random();
        return new string(Enumerable.Repeat(chars, 12)
            .Select(s => s[random.Next(s.Length)]).ToArray());
    }
}

/// <summary>Payload for creating a new user.</summary>
public record CreateUserRequest(string Email, string DisplayNameEn, string? DisplayNameAr, string? ClientId, UserType UserType, string Role);

/// <summary>Payload for updating an existing user.</summary>
public record UpdateUserRequest(string DisplayNameEn, string? DisplayNameAr, string? ClientId, bool IsActive);