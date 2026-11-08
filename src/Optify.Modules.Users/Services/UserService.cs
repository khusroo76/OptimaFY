using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Optify.Modules.Users.Domain;
using Optify.Shared.Results;

namespace Optify.Modules.Users.Services;

/// <summary>
/// High-level service handling user authentication (including OTP for external users),
/// password management (change, forgot, reset), and user listing operations.
/// </summary>
public sealed class UserService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly TokenService _tokens;
    private readonly IEmailService _emailService;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserService"/> class.
    /// </summary>
    /// <param name="users">Identity user manager.</param>
    /// <param name="roles">Identity role manager.</param>
    /// <param name="tokens">Service to generate JWT access tokens.</param>
    /// <param name="emailService">Service to send OTP and reset emails.</param>
    public UserService(
        UserManager<ApplicationUser> users,
        RoleManager<ApplicationRole> roles,
        TokenService tokens,
        IEmailService emailService)
    {
        _users = users;
        _roles = roles;
        _tokens = tokens;
        _emailService = emailService;
    }

    /// <summary>
    /// Authenticates a user based on their email and password.
    /// <para>
    /// If the user is an <see cref="UserType.Internal"/>, a JWT is returned immediately.
    /// </para>
    /// <para>
    /// If the user is an <see cref="UserType.External"/>, an OTP is generated and sent to 
    /// their registered email address. The method returns the special string <c>OTP_SENT</c> 
    /// to indicate the frontend must prompt the user for the OTP.
    /// </para>
    /// </summary>
    /// <param name="email">The user's email address (also the username).</param>
    /// <param name="password">The user's password.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the JWT string on success (internal users), 
    /// or <c>OTP_SENT</c> (external users), or an error message.
    /// </returns>
    public async Task<Result<string>> LoginAsync(string email, string password)
    {
        var user = await _users.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            return Result<string>.Fail("Invalid credentials or inactive account.");

        if (!await _users.CheckPasswordAsync(user, password))
            return Result<string>.Fail("Invalid credentials.");

        // Route based on UserType
        if (user.UserType == UserType.External)
        {
            // Generate a 6-digit OTP using Identity's Email provider
            var otp = await _users.GenerateUserTokenAsync(
                user, TokenOptions.DefaultEmailProvider, "EmailOTP");

            var emailBody = $@"
                <h3>Optify Login Verification</h3>
                <p>Your one-time password is: <strong>{otp}</strong></p>
                <p>This code will expire in 10 minutes.</p>
                <p>If you did not request this, please ignore this email.</p>";
            
            await _emailService.SendEmailAsync(user.Email!, "Your Optify Login OTP", emailBody);

            return Result<string>.Ok("OTP_SENT");
        }

        // Internal user: Issue JWT directly
        var roles = await _users.GetRolesAsync(user);
        return Result<string>.Ok(_tokens.CreateAccessToken(user, roles));
    }

    /// <summary>
    /// Verifies the One-Time Password (OTP) sent to an external user's email address.
    /// If valid, issues a JWT access token.
    /// </summary>
    /// <param name="email">The user's email address.</param>
    /// <param name="otp">The OTP code provided by the user.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the JWT string on success, or an error message.
    /// </returns>
    public async Task<Result<string>> VerifyOtpAndLoginAsync(string email, string otp)
    {
        var user = await _users.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            return Result<string>.Fail("User not found or inactive.");

        var isValid = await _users.VerifyUserTokenAsync(
            user, TokenOptions.DefaultEmailProvider, "EmailOTP", otp);

        if (!isValid)
            return Result<string>.Fail("Invalid or expired OTP.");

        var roles = await _users.GetRolesAsync(user);
        return Result<string>.Ok(_tokens.CreateAccessToken(user, roles));
    }

    /// <summary>
    /// Generates a password reset token and sends it to the user's registered email.
    /// </summary>
    /// <param name="email">The user's email address.</param>
    /// <returns>
    /// A <see cref="Result"/> indicating success. Note: For security reasons (preventing user enumeration),
    /// this always returns success even if the email does not exist in the system.
    /// </returns>
    public async Task<Result> ForgotPasswordAsync(string email)
    {
        var user = await _users.FindByEmailAsync(email);
        
        // SECURITY: We return OK even if the user doesn't exist so attackers 
        // cannot use this endpoint to guess valid email addresses.
        if (user is null || !user.IsActive)
            return Result.Ok(); 

        // Generate the secure token
        var token = await _users.GeneratePasswordResetTokenAsync(user);
        
        // URL-encode the token so it can be safely passed in a URL or email body
        var encodedToken = System.Net.WebUtility.UrlEncode(token);

        // In a real app, this would link to your React frontend, e.g.:
        // var resetLink = $"https://your-frontend.com/reset-password?email={email}&token={encodedToken}";
        
        var emailBody = $@"
            <h3>Optify Password Reset</h3>
            <p>You requested a password reset. Use the following code to reset your password:</p>
            <p><strong>{encodedToken}</strong></p>
            <p>If you did not request this, please ignore this email.</p>";
        
        await _emailService.SendEmailAsync(user.Email!, "Reset Your Optify Password", emailBody);

        return Result.Ok();
    }

    /// <summary>
    /// Resets the user's password using the token generated in the <see cref="ForgotPasswordAsync"/> step.
    /// </summary>
    /// <param name="email">The user's email address.</param>
    /// <param name="token">The reset token sent to their email.</param>
    /// <param name="newPassword">The new password to set.</param>
    /// <returns>A <see cref="Result"/> indicating success or failure.</returns>
    public async Task<Result> ResetPasswordAsync(string email, string token, string newPassword)
    {
        var user = await _users.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            return Result.Fail("Invalid request.");

        // Decode the token (if it was URL encoded)
        var decodedToken = System.Net.WebUtility.UrlDecode(token);

        var result = await _users.ResetPasswordAsync(user, decodedToken, newPassword);
        
        if (!result.Succeeded)
            return Result.Fail(string.Join("; ", result.Errors.Select(e => e.Description)));

        // If successful, clear the MustChangePassword flag just in case
        user.MustChangePassword = false;
        await _users.UpdateAsync(user);

        return Result.Ok();
    }

    /// <summary>
    /// Retrieves a list of all users along with their assigned roles.
    /// Intended for administrative dashboards.
    /// </summary>
    /// <returns>A read-only list of <see cref="UserSummary"/> records.</returns>
    public async Task<IReadOnlyList<UserSummary>> ListAsync()
    {
        var users = await _users.Users.ToListAsync();
        var result = new List<UserSummary>();
        
        foreach (var u in users)
        {
            var roles = await _users.GetRolesAsync(u);
            result.Add(new UserSummary(
                u.Id, 
                u.Email ?? "", 
                u.DisplayNameEn ?? "",
                u.ClientId ?? "", 
                u.UserType.ToString(), 
                roles.ToList(), 
                u.IsActive, 
                u.CreatedAt));
        }
        
        return result;
    }
}

/// <summary>
/// Read model for listing users in the administration dashboard.
/// </summary>
/// <param name="Id">The unique identifier of the user.</param>
/// <param name="Email">The user's email address.</param>
/// <param name="DisplayNameEn">The user's display name.</param>
/// <param name="ClientId">The associated client or corporate entity.</param>
/// <param name="UserType">The type of user (Internal/External).</param>
/// <param name="Roles">The roles assigned to the user.</param>
/// <param name="IsActive">Whether the user account is active.</param>
/// <param name="CreatedAt">The timestamp when the user was created.</param>
public sealed record UserSummary(
    string Id, string Email, string DisplayNameEn,
    string ClientId, string UserType, 
    IReadOnlyList<string> Roles, bool IsActive, DateTime CreatedAt);