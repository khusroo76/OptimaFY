namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// Sign-in policy. The only paths that mint a token are <c>POST /api/v1/core/auth/login</c> with its OTP
/// step and <c>POST /api/v1/core/auth/refresh</c>. The two legacy routes that predate them are still
/// mapped because a host mid-migration may still be pointed at them, but the staff one is off by default
/// and carries its own shared-secret gate: an employee code alone is not a credential.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "OptimumCore:Auth";

    /// <summary>
    /// <c>POST /api/auth/agent-token</c>. Off by default: an employee code is not a credential.
    /// </summary>
    public bool AllowLegacyEmployeeCodeTokens { get; set; }

    /// <summary>
    /// <c>POST /api/auth/applicant-token</c>. Off by default now that applicants sign in themselves: an IMS
    /// external id alone is no longer a credential (see <c>/api/v1/core/applicant/sign-in</c>).
    /// </summary>
    public bool AllowApplicantExternalIdTokens { get; set; }

    /// <summary>
    /// When set, even an enabled legacy route requires this shared secret in
    /// <see cref="LegacyTokenHeaderName"/>. Empty means "the enable flag is the only gate".
    /// </summary>
    public string LegacyTokenKey { get; set; } = string.Empty;

    public string LegacyTokenHeaderName { get; set; } = "X-Legacy-Token-Key";

    /// <summary>Consecutive wrong passwords before the account locks.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The password rules a set, change or reset is judged against.</summary>
    public PasswordPolicyOptions Password { get; set; } = new();

    /// <summary>
    /// Echo a freshly issued one-time code in the sign-in response when the caller sends
    /// <c>isDev: 1</c>. Off by default and refused when off, so a production host cannot be talked into
    /// returning a second factor over the wire. The code is still a real, hashed, single-use challenge.
    /// </summary>
    public bool AllowDevOtpResponse { get; set; }

    /// <summary>How long an issued code stays redeemable.</summary>
    public int OtpExpirySeconds { get; set; } = 300;

    /// <summary>Wrong codes accepted before a challenge is burned.</summary>
    public int OtpMaxAttempts { get; set; } = 5;
}

/// <summary>The password rules. Config key <c>OptimumCore:Auth:Password</c>.</summary>
public sealed class PasswordPolicyOptions
{
    public int MinLength { get; set; } = 10;

    public int MaxLength { get; set; } = 128;

    public bool RequireUpper { get; set; } = true;

    public bool RequireLower { get; set; } = true;

    public bool RequireDigit { get; set; } = true;

    public bool RequireSpecial { get; set; } = true;
}

/// <summary>One unmet rule: the code the form branches on and the sentence it shows.</summary>
public sealed record PasswordViolation(string Code, string Message);

/// <summary>Stable per-rule codes: a rejected password answers one error per unmet rule.</summary>
public static class PasswordRuleCodes
{
    public const string Required = "password_required";
    public const string TooShort = "password_too_short";
    public const string TooLong = "password_too_long";
    public const string NeedsUpper = "password_needs_upper";
    public const string NeedsLower = "password_needs_lower";
    public const string NeedsDigit = "password_needs_digit";
    public const string NeedsSpecial = "password_needs_special";
}

/// <summary>
/// The one place a password is judged. Registration, an administrator reset, first-login and
/// change-password all call it, so a weak password cannot slip in through the route that forgot.
/// </summary>
public static class PasswordPolicy
{
    public const string Field = "newPassword";

    public const string CurrentField = "currentPassword";

    /// <summary>A password shorter than this is refused whatever the host configured.</summary>
    private const int FloorLength = 8;

    /// <summary>
    /// The window a password is judged against. Clamped once here so the policy screen cannot advertise a
    /// rule the check does not apply, and so a host that sets a maximum below the minimum cannot make every
    /// password fail both rules at once.
    /// </summary>
    public static (int MinLength, int MaxLength) Lengths(PasswordPolicyOptions options)
    {
        var minimum = Math.Max(FloorLength, options.MinLength);

        return (minimum, Math.Max(minimum, options.MaxLength));
    }

    private const string Specials = "!@#$%^&*()-_=+[]{};:,.<>?/|~\u0060";

    /// <summary>Every unmet rule, in a stable order, so the form can highlight each one.</summary>
    public static IReadOnlyList<PasswordViolation> Evaluate(string? password, PasswordPolicyOptions options)
    {
        var violations = new List<PasswordViolation>();

        if (string.IsNullOrWhiteSpace(password))
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.Required, "A password is required."));

            return violations;
        }

        var (minimum, maximum) = Lengths(options);

        if (password.Length < minimum)
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.TooShort,
                $"At least {minimum} characters are required."));
        }

        if (password.Length > maximum)
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.TooLong,
                $"At most {maximum} characters are allowed."));
        }

        if (options.RequireUpper && !password.Any(char.IsUpper))
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.NeedsUpper,
                "At least one upper-case letter is required."));
        }

        if (options.RequireLower && !password.Any(char.IsLower))
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.NeedsLower,
                "At least one lower-case letter is required."));
        }

        if (options.RequireDigit && !password.Any(char.IsDigit))
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.NeedsDigit,
                "At least one digit is required."));
        }

        if (options.RequireSpecial && !password.Any(character => Specials.Contains(character)))
        {
            violations.Add(new PasswordViolation(PasswordRuleCodes.NeedsSpecial,
                "At least one special character is required."));
        }

        return violations;
    }

    /// <summary>Null when the password is acceptable, otherwise the first reason to hand back.</summary>
    public static string? Validate(string? password, AuthOptions options) =>
        Evaluate(password, options.Password).Select(violation => violation.Message).FirstOrDefault();
}
