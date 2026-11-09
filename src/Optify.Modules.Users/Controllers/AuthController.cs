using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

using Optify.Modules.Users.Domain;
using Optify.Modules.Users.Services;
using Optify.Shared.Errors;
using Optify.Shared.Results;


namespace Optify.Modules.Users.Controllers;

/// <summary>
/// Handles authentication, password changes, and 2FA setup.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly UserService _users;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuthController"/> class.
    /// </summary>
    public AuthController(UserService users) => _users = users;

    /// <summary>
    /// Authenticates a user based on their email and password.
    /// </summary>
    /// <param name="request">The login credentials (email and password).</param>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var result = await _users.LoginAsync(request.Email, request.Password);
        
        if (!result.IsSuccess)
        {
            var errorCode = result.Error?.Contains("inactive") == true 
                ? ErrorCode.AccountInactive 
                : ErrorCode.InvalidCredentials;

            return Unauthorized(new ApiErrorResponse
            {
                Status = new StatusDto
                {
                    Success = false,
                    Message = "Authentication failed.",
                    Errors = new List<ValidationErrorDto>
                    {
                        new ValidationErrorDto
                        {
                            Code = (int)errorCode,
                            CodeString = ErrorCodes.GetString(errorCode),
                            Field = "email",
                            Message = result.Error ?? "Invalid credentials."
                        }
                    }
                }
            });
        }

        if (result.Value == "OTP_SENT")
        {
            return Ok(new 
            { 
                requiresOtp = true, 
                message = "A one-time password has been sent to your registered email address." 
            });
        }

        return Ok(new { accessToken = result.Value, requiresOtp = false });
    }

    /// <summary>
    /// Verifies the One-Time Password (OTP).
    /// </summary>
    /// <param name="request">The email address and the OTP code received.</param>
    [HttpPost("verify-otp")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request)
    {
        var result = await _users.VerifyOtpAndLoginAsync(request.Email, request.Otp);
        
        if (!result.IsSuccess)
        {
            return Unauthorized(new ApiErrorResponse
            {
                Status = new StatusDto
                {
                    Success = false,
                    Message = "OTP verification failed.",
                    Errors = new List<ValidationErrorDto>
                    {
                        new ValidationErrorDto
                        {
                            Code = (int)ErrorCode.InvalidOtp,
                            CodeString = ErrorCodes.GetString(ErrorCode.InvalidOtp),
                            Field = "otp",
                            Message = result.Error ?? "Invalid or expired OTP."
                        }
                    }
                }
            });
        }

        return Ok(new { accessToken = result.Value });
    }

    /// <summary>
    /// Allows a logged-in user to change their own password.
    /// </summary>
    /// <param name="request">The current and new passwords.</param>
    /// <param name="userManager">Injected Identity user manager.</param>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request, 
        [FromServices] UserManager<ApplicationUser> userManager)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) 
            return Unauthorized();

        var user = await userManager.FindByIdAsync(userId);
        if (user is null) 
            return NotFound();

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        
        if (!result.Succeeded)
        {
            return BadRequest(new ApiErrorResponse
            {
                Status = new StatusDto
                {
                    Success = false,
                    Message = "Password change failed.",
                    Errors = result.Errors.Select(e => new ValidationErrorDto
                    {
                        Code = (int)ErrorCode.PasswordTooWeak,
                        CodeString = ErrorCodes.GetString(ErrorCode.PasswordTooWeak),
                        Field = "newPassword",
                        Message = e.Description
                    }).ToList()
                }
            });
        }

        user.MustChangePassword = false;
        await userManager.UpdateAsync(user);

        return Ok(new { message = "Password changed successfully." });
    }

    /// <summary>
    /// Initiates the "Forgot Password" flow.
    /// </summary>
    /// <param name="request">The payload containing the user's email address.</param>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        await _users.ForgotPasswordAsync(request.Email);
        
        return Ok(new 
        { 
            message = "If an account with that email exists, a password reset code has been sent." 
        });
    }

    /// <summary>
    /// Completes the "Forgot Password" flow.
    /// </summary>
    /// <param name="request">The payload containing the email, reset token, and new password.</param>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var result = await _users.ResetPasswordAsync(request.Email, request.Token, request.NewPassword);
        
        if (!result.IsSuccess)
        {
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
                            Code = (int)ErrorCode.BusinessError,
                            CodeString = ErrorCodes.GetString(ErrorCode.BusinessError),
                            Field = "token",
                            Message = result.Error ?? "Invalid or expired token."
                        }
                    }
                }
            });
        }

        return Ok(new { message = "Password has been successfully reset. You can now log in." });
    }
}

/// <summary>Payload for user login.</summary>
public sealed record LoginRequest(string Email, string Password);

/// <summary>Payload for verifying the OTP.</summary>
public sealed record VerifyOtpRequest(string Email, string Otp);

/// <summary>Payload for changing a password.</summary>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>Payload to request a password reset token.</summary>
public sealed record ForgotPasswordRequest(string Email);

/// <summary>Payload to complete a password reset.</summary>
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);