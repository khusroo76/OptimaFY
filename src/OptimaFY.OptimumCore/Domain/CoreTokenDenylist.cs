namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A revoked access token, keyed on its jti and kept only until the token would have expired anyway. The
/// JWT validation in OptimaFY.Core/Security consults it, so logout kills a bearer token on every host
/// that registers the checker instead of waiting out the remaining lifetime.
/// </summary>
public sealed class CoreTokenDenylist
{
    /// <summary>The token id (jti claim). Primary key: denylisting twice is a no-op, not a duplicate.</summary>
    public string TokenId { get; private set; } = string.Empty;

    public UserType UserType { get; private set; }

    public Guid SubjectId { get; private set; }

    public DateTimeOffset RevokedAt { get; private set; }

    /// <summary>The token exp: the row can be pruned the moment it passes, so the table stays bounded.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public static CoreTokenDenylist Deny(
        string tokenId,
        UserType userType,
        Guid subjectId,
        DateTimeOffset expiresAt,
        DateTimeOffset at,
        string reason) => new()
    {
        TokenId = tokenId,
        UserType = userType,
        SubjectId = subjectId,
        RevokedAt = at,
        ExpiresAt = expiresAt,
        Reason = reason,
    };
}
