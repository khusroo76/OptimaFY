using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Optify.Modules.Users.Domain;
using Optify.Modules.Users.Services;

namespace Optify.Modules.Users.Controllers;

/// <summary>
/// Handles authentication (including OTP for external users), password management 
/// (change, forgot, reset), and 2FA setup.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly UserService _users;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuthController"/> class.
    /// </summary>
    /// <param name="users">The user service handling business logic.</param>
    public AuthController(UserService users) => _users = users;

    // ========================================================================
    // 1. LOGIN & OTP
    // ========================================================================

    /// <summary>
    /// Authenticates a user based on their email and password.
    /// <para>
    /// For <see cref="UserType.Internal"/> users, returns a JWT immediately.
    /// </para>
    /// <para>
    /// For <see cref="UserType.External"/> users, generates an OTP, sends it to their email,
    /// and returns a signal (<c>requiresOtp: true</c>) to the frontend.
    /// </para>
    /// </summary>
    /// <param name="request">The login credentials (email and password).</param>
    /// <returns>
    /// <c>200 OK</c> with either <c>{ accessToken: "..." }</c> or <c>{ requiresOtp: true }</c>.
    /// <br/>
    /// <c>401 Unauthorized</c> if credentials are invalid or the account is inactive.
    /// </returns>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var result = await _users.LoginAsync(request.Email, request.Password);
        
        if (!result.IsSuccess)
            return Unauthorized(new { error = result.Error });

        // Check if the service indicates an OTP was sent (External User)
        if (result.Value == "OTP_SENT")
        {
            return Ok(new 
            { 
                requiresOtp = true, 
                message = "A one-time password has been sent to your registered email address." 
            });
        }

        // Otherwise, it's a JWT for an Internal User
        return Ok(new { accessToken = result.Value, requiresOtp = false });
    }

    /// <summary>
    /// Verifies the One-Time Password (OTP) sent to an external user's email address.
    /// If valid, issues a JWT access token.
    /// </summary>
    /// <param name="request">The email address and the OTP code received.</param>
    /// <returns>
    /// <c>200 OK</c> with <c>{ accessToken: "..." }</c> on success.
    /// <br/>
    /// <c>401 Unauthorized</c> if the OTP is invalid or expired.
    /// </returns>
    [HttpPost("verify-otp")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request)
    {
        var result = await _users.VerifyOtpAndLoginAsync(request.Email, request.Otp);
        
        return result.IsSuccess
            ? Ok(new { accessToken = result.Value })
            : Unauthorized(new { error = result.Error });
    }

    // ========================================================================
    // 2. PASSWORD MANAGEMENT
    // ========================================================================

    /// <summary>
    /// Allows a logged-in user to change their own password.
    /// </summary>
    /// <param name="request">The current and new passwords.</param>
    /// <param name="userManager">Injected Identity user manager.</param>
    /// <returns>
    /// <c>200 OK</c> on success.
    /// <br/>
    /// <c>400 Bad Request</c> if the current password is wrong or the new password violates policy.
    /// </returns>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request, 
        [FromServices] UserManager<ApplicationUser> userManager)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value 
                     ?? User.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value;
                     
        if (string.IsNullOrEmpty(userId)) 
            return Unauthorized();

        var user = await userManager.FindByIdAsync(userId);
        if (user is null) 
            return NotFound();

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        
        if (!result.Succeeded)
            return BadRequest(new { error = string.Join("; ", result.Errors.Select(e => e.Description)) });

        // Clear the first-login flag if it was set
        user.MustChangePassword = false;
        await userManager.UpdateAsync(user);

        return Ok(new { message = "Password changed successfully." });
    }

    /// <summary>
    /// Initiates the "Forgot Password" flow. 
    /// Generates a reset token and sends it to the user's registered email address.
    /// </summary>
    /// <param name="request">The payload containing the user's email address.</param>
    /// <returns>
    /// A 200 OK response regardless of whether the email exists in the system 
    /// (security best practice to prevent email enumeration attacks).
    /// </returns>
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
    /// Completes the "Forgot Password" flow by validating the reset token and setting the new password.
    /// </summary>
    /// <param name="request">The payload containing the email, reset token, and new password.</param>
    /// <returns>
    /// A 200 OK response if successful.
    /// <br/>
    /// A 400 Bad Request if the token is invalid/expired, or if the new password does not meet complexity requirements.
    /// </returns>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var result = await _users.ResetPasswordAsync(request.Email, request.Token, request.NewPassword);
        
        return result.IsSuccess
            ? Ok(new { message = "Password has been successfully reset. You can now log in." })
            : BadRequest(new { error = result.Error });
    }

    // ========================================================================
    // 3. TWO-FACTOR AUTHENTICATION (2FA)
    // ========================================================================

    /// <summary>
    /// Generates a 2FA authenticator key and QR code URI for the user.
    /// </summary>
    /// <param name="userManager">Injected Identity user manager.</param>
    /// <returns>
    /// <c>200 OK</c> with the shared key and OTP Auth URI.
    /// <br/>
    /// <c>404 Not Found</c> if the user does not exist.
    /// </returns>
    [HttpPost("2fa/setup")]
    [Authorize]
    public async Task<IActionResult> Setup2Fa([FromServices] UserManager<ApplicationUser> userManager)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var user = await userManager.FindByIdAsync(userId!);
        if (user is null) 
            return NotFound();

        var unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(unformattedKey))
        {
            await userManager.ResetAuthenticatorKeyAsync(user);
            unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
        }

        var email = await userManager.GetEmailAsync(user);
        var authenticatorUri = $"otpauth://totp/Optify:{email}?secret={unformattedKey}&issuer=Optify&digest=SHA1";

        return Ok(new { sharedKey = unformattedKey, authenticatorUri });
    }

    /// <summary>
    /// Verifies the 6-digit code from the authenticator app and enables 2FA.
    /// </summary>
    /// <param name="verificationCode">The 6-digit code from the authenticator app.</param>
    /// <param name="userManager">Injected Identity user manager.</param>
    /// <returns>
    /// <c>200 OK</c> with recovery codes on success.
    /// <br/>
    /// <c>400 Bad Request</c> if the verification code is invalid.
    /// </returns>
    [HttpPost("2fa/enable")]
    [Authorize]
    public async Task<IActionResult> Enable2Fa(
        [FromBody] string verificationCode, 
        [FromServices] UserManager<ApplicationUser> userManager)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var user = await userManager.FindByIdAsync(userId!);
        if (user is null) 
            return NotFound();

        var isValid = await userManager.VerifyTwoFactorTokenAsync(
            user, userManager.Options.Tokens.AuthenticatorTokenProvider, verificationCode);

        if (!isValid)
            return BadRequest(new { error = "Invalid verification code." });

        await userManager.SetTwoFactorEnabledAsync(user, true);
        
        var recoveryCodes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);

        return Ok(new { message = "2FA enabled successfully.", recoveryCodes });
    }
}

// ============================================================================
// DATA TRANSFER OBJECTS (DTOs)
// ============================================================================

/// <summary>Payload for user login.</summary>
/// <param name="Email">The user's email address (username).</param>
/// <param name="Password">The user's password.</param>
public sealed record LoginRequest(string Email, string Password);

/// <summary>Payload for verifying the OTP sent to external users.</summary>
/// <param name="Email">The user's email address.</param>
/// <param name="Otp">The one-time password received via email.</param>
public sealed record VerifyOtpRequest(string Email, string Otp);

/// <summary>Payload for changing a password while logged in.</summary>
/// <param name="CurrentPassword">The user's current password.</param>
/// <param name="NewPassword">The new password to set.</param>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>Payload to request a password reset token.</summary>
/// <param name="Email">The user's registered email address.</param>
public sealed record ForgotPasswordRequest(string Email);

/// <summary>Payload to complete a password reset.</summary>
/// <param name="Email">The user's registered email address.</param>
/// <param name="Token">The reset token received via email.</param>
/// <param name="NewPassword">The new password to set.</param>
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);