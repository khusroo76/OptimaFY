using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Optify.Modules.Users.Services;

namespace Optify.Modules.Users.Controllers;

/// <summary>
/// Administrative endpoints for managing users.
/// </summary>
[ApiController]
[Route("api/users")]
[Authorize(Policy = "AdminOnly")]
public sealed class UsersController : ControllerBase
{
    private readonly UserAdminService _adminService;
    private readonly UserService _userService;

    /// <summary>
    /// Initializes a new instance of the <see cref="UsersController"/> class.
    /// </summary>
    public UsersController(UserAdminService adminService, UserService userService)
    {
        _adminService = adminService;
        _userService = userService;
    }

    /// <summary>
    /// Creates a new user and returns a generated password for their first login.
    /// </summary>
    /// <param name="request">The user creation payload.</param>
    /// <returns>The generated password on success.</returns>
    [HttpPost]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        var result = await _adminService.CreateUserAsync(request);
        return result.IsSuccess 
            ? Ok(new { generatedPassword = result.Value })
            : BadRequest(new { error = result.Error });
    }

    /// <summary>
    /// Retrieves a list of all users in the system.
    /// </summary>
    /// <returns>A list of user summaries.</returns>
    [HttpGet]
    public async Task<IActionResult> GetAllUsers()
    {
        var users = await _userService.ListAsync();
        return Ok(users);
    }

    /// <summary>
    /// Updates a user's profile details.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    /// <param name="request">The updated details.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateUser(string id, [FromBody] UpdateUserRequest request)
    {
        var result = await _adminService.UpdateUserAsync(id, request);
        return result.IsSuccess ? NoContent() : BadRequest(new { error = result.Error });
    }

    /// <summary>
    /// Activates or deactivates a user account.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    /// <param name="isActive">True to activate, false to deactivate.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPatch("{id}/status")]
    public async Task<IActionResult> SetStatus(string id, [FromBody] bool isActive)
    {
        var result = await _adminService.SetActivationStatusAsync(id, isActive);
        return result.IsSuccess ? NoContent() : BadRequest(new { error = result.Error });
    }

    /// <summary>
    /// Resets a user's password and returns a new temporary password.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    /// <returns>The new temporary password on success.</returns>
    [HttpPost("{id}/reset-password")]
    public async Task<IActionResult> ResetPassword(string id)
    {
        var result = await _adminService.ResetPasswordAsync(id);
        return result.IsSuccess 
            ? Ok(new { tempPassword = result.Value }) 
            : BadRequest(new { error = result.Error });
    }

    /// <summary>
    /// Replaces the user's current role with the specified role.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    /// <param name="role">The new role name.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("{id}/role")]
    public async Task<IActionResult> AssignRole(string id, [FromBody] string role)
    {
        var result = await _adminService.AssignRoleAsync(id, role);
        return result.IsSuccess ? NoContent() : BadRequest(new { error = result.Error });
    }
}