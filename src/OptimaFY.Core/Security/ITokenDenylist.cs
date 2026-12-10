namespace OptimaFY.Core.Security;

/// <summary>
/// The revocation list the shared JWT validation consults on every authenticated request. A host that
/// owns sessions registers an implementation; a host that does not registers nothing and keeps the old
/// behaviour (a token lives until it expires), so the hook is additive rather than mandatory.
/// </summary>
public interface ITokenDenylist
{
    /// <summary>True when the token id (<c>jti</c>) has been revoked and must not authenticate.</summary>
    Task<bool> IsRevokedAsync(string tokenId, CancellationToken cancellationToken = default);
}
