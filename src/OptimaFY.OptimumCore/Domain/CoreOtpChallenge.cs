using System.Security.Cryptography;
using System.Text;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>What a one-time code is for. A challenge is only redeemable by the flow that issued it.</summary>
public enum OtpPurpose
{
    /// <summary>The second step of a v1 sign-in.</summary>
    SignIn,
    /// <summary>A password change or reset: both the applicant and the corporate portal confirm routes redeem it.</summary>
    PasswordReset,
}

/// <summary>
/// A six-digit one-time code issued to a principal. The code itself is never stored: the row keeps a
/// per-challenge salt and a SHA-256 hash over <c>salt:code</c>, so reading the table (or a database
/// backup) does not hand anyone a working second factor. Expiry, attempt count and single use are
/// properties of the row rather than of the caller's memory, which is what makes a code impossible to
/// replay against a fresh process.
/// </summary>
public sealed class CoreOtpChallenge
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Public handle echoed to the client (<c>otp_1f3a9c2d</c>); never the code.</summary>
    public string ChallengeId { get; private set; } = string.Empty;

    public UserType UserType { get; private set; }

    public Guid SubjectId { get; private set; }

    public OtpPurpose Purpose { get; private set; }

    public string Salt { get; private set; } = string.Empty;

    /// <summary>Hex SHA-256 over <c>{salt}:{code}</c>.</summary>
    public string CodeHash { get; private set; } = string.Empty;

    public int Attempts { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public bool IsConsumed => ConsumedAt is not null;

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public static CoreOtpChallenge Create(
        string challengeId,
        UserType userType,
        Guid subjectId,
        OtpPurpose purpose,
        string salt,
        string codeHash,
        DateTimeOffset now,
        DateTimeOffset expiresAt) => new()
        {
            ChallengeId = challengeId,
            UserType = userType,
            SubjectId = subjectId,
            Purpose = purpose,
            Salt = salt,
            CodeHash = codeHash,
            CreatedAt = now,
            ExpiresAt = expiresAt,
        };

    /// <summary>The one place a code is turned into a stored hash, so issue and redeem cannot drift.</summary>
    public static string HashCode(string salt, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{code}")));

    /// <summary>Constant-time comparison, so a wrong code leaks nothing through timing.</summary>
    public bool Matches(string code) => CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(CodeHash),
        Encoding.UTF8.GetBytes(HashCode(Salt, code.Trim())));

    public void RecordFailedAttempt() => Attempts++;

    public void Consume(DateTimeOffset now) => ConsumedAt = now;
}
