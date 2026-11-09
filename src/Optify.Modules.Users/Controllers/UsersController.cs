using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Optify.Modules.Users.Services;
using Optify.Shared.Errors;
using Optify.Shared.Results;


namespace Optify.Modules.Users.Controllers;

/// <summary>
/// Administrative endpoints for managing users.
/// All endpoints are POST requests and require the <c>SystemAdmin</c> role.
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
    /// Creates a new user and returns a generated password.
    /// </summary>
    /// <param name="request">The user creation payload.</param>
    [HttpPost("create")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        var result = await _adminService.CreateUserAsync(request);
        
        if (result.IsSuccess)
            return Ok(new { generatedPassword = result.Value });

        var errorCode = result.Error?.Contains("exists") == true 
            ? ErrorCode.DuplicateEmail 
            : ErrorCode.BusinessError;

        return BadRequest(new ApiErrorResponse
        {
            Status = new StatusDto
            {
                Success = false,
                Message = "User creation failed.",
                Errors = new List<ValidationErrorDto>
                {
                    new ValidationErrorDto
                    {
                        Code = (int)errorCode,
                        CodeString = ErrorCodes.GetString(errorCode),
                        Field = "email",
                        Message = result.Error ?? "An unexpected error occurred."
                    }
                }
            }
        });
    }

    /// <summary>
    /// Retrieves a list of all users.
    /// </summary>
    [HttpPost("get-all")]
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
    [HttpPost("{id}/update")]
    public async Task<IActionResult> UpdateUser(string id, [FromBody] UpdateUserRequest request)
    {
        var result = await _adminService.UpdateUserAsync(id, request);
        
        if (result.IsSuccess) return NoContent();

        return BadRequest(new ApiErrorResponse
        {
            Status = new StatusDto
            {
                Success = false,
                Message = "Update failed.",
                Errors = new List<ValidationErrorDto>
                {
                    new ValidationErrorDto
                    {
                        Code = (int)ErrorCode.UserNotFound,
                        CodeString = ErrorCodes.GetString(ErrorCode.UserNotFound),
                        Field = "id",
                        Message = result.Error ?? "User not found."
                    }
                }
            }
        });
    }

    /// <summary>
    /// Activates or deactivates a user account.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    /// <param name="request">The activation status payload.</param>
    [HttpPost("{id}/status")]
    public async Task<IActionResult> SetStatus(string id, [FromBody] SetStatusRequest request)
    {
        var result = await _adminService.SetActivationStatusAsync(id, request.IsActive);
        
        if (result.IsSuccess) return NoContent();

        return BadRequest(new ApiErrorResponse
        {
            Status = new StatusDto
            {
                Success = false,
                Message = "Status update failed.",
                Errors = new List<ValidationErrorDto>
                {
                    new ValidationErrorDto
                    {
                        Code = (int)ErrorCode.UserNotFound,
                        CodeString = ErrorCodes.GetString(ErrorCode.UserNotFound),
                        Field = "id",
                        Message = result.Error ?? "User not found."
                    }
                }
            }
        });
    }

    /// <summary>
    /// Resets a user's password and returns a new temporary password.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    [HttpPost("{id}/reset-password")]
    public async Task<IActionResult> ResetPassword(string id)
    {
        var result = await _adminService.ResetPasswordAsync(id);
        
        if (result.IsSuccess) 
            return Ok(new { tempPassword = result.Value });

        return BadRequest(new ApiErrorResponse
        {
            Status = new StatusDto
            {
                Success = false,
                Message = "Password reset failed.",
                Errors = new List<ValidationErrorDto>
                {
                    new ValidationErrorDto
                    {
                        Code = (int)ErrorCode.UserNotFound,
                        CodeString = ErrorCodes.GetString(ErrorCode.UserNotFound),
                        Field = "id",
                        Message = result.Error ?? "User not found."
                    }
                }
            }
        });
    }

    /// <summary>
    /// Replaces the user's current role with the specified role.
    /// </summary>
    /// <param name="id">The user's unique identifier.</param>
    /// <param name="request">The payload containing the new role name.</param>
    [HttpPost("{id}/assign-role")]
    public async Task<IActionResult> AssignRole(string id, [FromBody] AssignRoleRequest request)
    {
        var result = await _adminService.AssignRoleAsync(id, request.Role);
        
        if (result.IsSuccess) return NoContent();

        var errorCode = result.Error?.Contains("Role") == true 
            ? ErrorCode.RoleNotFound 
            : ErrorCode.UserNotFound;

        return BadRequest(new ApiErrorResponse
        {
            Status = new StatusDto
            {
                Success = false,
                Message = "Role assignment failed.",
                Errors = new List<ValidationErrorDto>
                {
                    new ValidationErrorDto
                    {
                        Code = (int)errorCode,
                        CodeString = ErrorCodes.GetString(errorCode),
                        Field = errorCode == ErrorCode.RoleNotFound ? "role" : "id",
                        Message = result.Error ?? "An unexpected error occurred."
                    }
                }
            }
        });
    }
}

/// <summary>Payload for setting a user's activation status.</summary>
public sealed record SetStatusRequest(bool IsActive);

/// <summary>Payload for assigning a role to a user.</summary>
public sealed record AssignRoleRequest(string Role);