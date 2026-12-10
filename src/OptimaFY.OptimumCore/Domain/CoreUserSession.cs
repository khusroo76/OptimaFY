using System.Security.Cryptography;
using System.Text;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// One row per sign-in. It holds the refresh token as a hash, so the table cannot be replayed, and the
/// revokedAt stamp is what makes logout mean something: the access token dies with the jti denylist, the
/// refresh token dies here.
/// </summary>
public sealed class CoreUserSession
{
    public const string Prefix = "sess_";

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The public id the client sees; never the primary key, so an id never leaks a row count.</summary>
    public string SessionId { get; private set; } = string.Empty;

    public UserType UserType { get; private set; }

    public Guid SubjectId { get; private set; }

    /// <summary>SHA-256 of the refresh token: a high-entropy random value, so no salt or KDF is needed.</summary>
    public string RefreshTokenHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>
    /// Why the row died: <c>logout</c>, <c>rotated</c>, <c>reuse-detected</c>, <c>password-reset</c>,
    /// <c>deactivated</c> or <c>roles-changed</c>.
    /// </summary>
    public string? RevokedReason { get; private set; }

    /// <summary>The session that replaced this one when the pair was rotated; null otherwise.</summary>
    public string? ReplacedBySessionId { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static CoreUserSession Start(
        UserType userType,
        Guid subjectId,
        string refreshToken,
        DateTimeOffset at,
        TimeSpan lifetime) => new()
    {
        SessionId = Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(),
        UserType = userType,
        SubjectId = subjectId,
        RefreshTokenHash = Hash(refreshToken),
        CreatedAt = at,
        ExpiresAt = at.Add(lifetime),
        LastUsedAt = at,
    };

    public bool IsLive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    /// <summary>
    /// Rotation: the presented token is spent, and the row remembers which session replaced it. The
    /// successor is a new row with its own token, so the old hash is never left valid anywhere.
    /// </summary>
    public void HandOver(string successorSessionId, DateTimeOffset at)
    {
        LastUsedAt = at;
        ReplacedBySessionId = successorSessionId;
        Revoke(at, "rotated");
    }

    public void Touch(DateTimeOffset at) => LastUsedAt = at;

    public void Revoke(DateTimeOffset at, string reason)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = at;
        RevokedReason = reason;
    }

    public bool Matches(string refreshToken) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(RefreshTokenHash),
            Encoding.ASCII.GetBytes(Hash(refreshToken)));

    public static string Hash(string refreshToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken))).ToLowerInvariant();
}
