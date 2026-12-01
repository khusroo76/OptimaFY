namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// Sign-in policy. The two legacy flags exist because the employee-code/applicant routes predate
/// password sign-in: they are off for staff by default, so a host that forgets to configure this
/// section cannot mint a token from an employee code alone. Enable them only for a demo whose
/// callers have not moved to <c>POST /api/v1/core/auth/login</c> yet.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "OptimumCore:Auth";

    /// <summary>
    /// <c>POST /api/auth/agent-token</c>. Off by default: an employee code is not a credential.
    /// </summary>
    public bool AllowLegacyEmployeeCodeTokens { get; set; }

    /// <summary>
    /// <c>POST /api/auth/applicant-token</c>. On by default: an applicant has no password in this
    /// build and IMS remains the system of record for their identity.
    /// </summary>
    public bool AllowApplicantExternalIdTokens { get; set; } = true;

    /// <summary>
    /// When set, even an enabled legacy route requires this shared secret in
    /// <see cref="LegacyTokenHeaderName"/>. Empty means "the enable flag is the only gate".
    /// </summary>
    public string LegacyTokenKey { get; set; } = string.Empty;

    public string LegacyTokenHeaderName { get; set; } = "X-Legacy-Token-Key";

    /// <summary>Consecutive wrong passwords before the account locks.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Minimum password length accepted when a password is set or reset.</summary>
    public int MinPasswordLength { get; set; } = 10;

    /// <summary>
    /// Echo a freshly issued one-time code in the sign-in response when the caller sends
    /// <c>isDev: 1</c>. Off by default and refused with 403 when off, so a production host cannot be
    /// talked into returning a second factor over the wire. The code is still a real, hashed,
    /// single-use challenge — the flag only decides whether the caller may see it.
    /// </summary>
    public bool AllowDevOtpResponse { get; set; }

    /// <summary>How long an issued code stays redeemable.</summary>
    public int OtpExpirySeconds { get; set; } = 300;

    /// <summary>Wrong codes accepted before a challenge is burned.</summary>
    public int OtpMaxAttempts { get; set; } = 5;
}

/// <summary>
/// The one place a password is judged. Registration, an administrator reset and the bootstrap all
/// call it, so a weak password cannot slip in through the route that forgot to check.
/// </summary>
public static class PasswordPolicy
{
    public const string Field = "newPassword";

    /// <summary>Null when the password is acceptable, otherwise the reason to hand back to the caller.</summary>
    public static string? Validate(string? password, AuthOptions options)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return "A password is required.";
        }

        var minimum = Math.Max(8, options.MinPasswordLength);

        return password.Trim().Length < minimum
            ? $"The password must be at least {minimum} characters long."
            : null;
    }
}
