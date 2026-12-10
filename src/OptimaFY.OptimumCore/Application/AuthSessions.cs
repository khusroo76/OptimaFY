using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

/// <summary>The pair a client keeps after a sign-in or a rotation.</summary>
public sealed record SessionGrant(string SessionId, string RefreshToken, DateTimeOffset RefreshExpiresAt);

/// <summary>
/// The body <c>refresh</c> and <c>logout</c> accept. Nullable so a missing body answers with the field
/// named rather than a binding error, and shared so the two routes cannot disagree on the JSON name.
/// </summary>
public sealed record RefreshRequest(string? RefreshToken)
{
    public const string Field = "refreshToken";
}

/// <summary>Who a refreshed pair belongs to, so the caller can re-read its claims.</summary>
public sealed record RefreshedSession(UserType UserType, Guid SubjectId, SessionGrant Grant);

/// <summary>What a logout actually did, so the answer reports it instead of a bare 200.</summary>
public sealed record LogoutOutcome(string? RevokedSessionId, DateTimeOffset? AccessTokenExpiresAt);

/// <summary>
/// Sessions and the jti denylist. Two rows make logout real: <see cref="CoreUserSession"/> kills the
/// refresh token, <see cref="CoreTokenDenylist"/> kills the access token on every host that registers the
/// shared validation hook. Neither table keeps a plaintext secret, and both are swept by expiry.
/// </summary>
public sealed class AuthSessions : ITokenDenylist
{
    /// <summary>Marks a plaintext refresh token as one, so it is recognisable in a log without being usable.</summary>
    public const string RefreshPrefix = "rt_";

    private const string InvalidMessage = "The refresh token is not valid. Sign in again.";

    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly JwtOptions _jwt;

    public AuthSessions(OptimumCoreDbContext db, ISystemClock clock, IOptions<JwtOptions> jwt)
    {
        _db = db;
        _clock = clock;
        _jwt = jwt.Value;
    }

    /// <summary>
    /// The refresh window. It outlives the access token on purpose: the short-lived token is what a stolen
    /// copy can do damage with, so it is measured in minutes while the pair can be renewed for hours.
    /// </summary>
    private TimeSpan RefreshLifetime => TimeSpan.FromMinutes(Math.Max(5, _jwt.RefreshTokenMinutes));

    /// <summary>
    /// Opens a session for a verified principal. The caller owns <c>SaveChanges</c>, so the row commits in
    /// the same transaction as the credential bookkeeping and the audit entry.
    /// </summary>
    public async Task<SessionGrant> StartAsync(
        UserType userType,
        Guid subjectId,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var refreshToken = NewRefreshToken();
        var session = CoreUserSession.Start(userType, subjectId, refreshToken, now, RefreshLifetime);

        _db.UserSessions.Add(session);

        await PruneAsync(now, cancellationToken);

        return new SessionGrant(session.SessionId, refreshToken, session.ExpiresAt);
    }

    /// <summary>
    /// Rotates a pair: the presented refresh token is spent and a new session replaces it, so a stolen
    /// token is usable at most once - and a second use of it also revokes every live session of that
    /// principal, because a spent token coming back is the signature of a replay rather than of a user.
    /// </summary>
    public async Task<Result<RefreshedSession>> RefreshAsync(
        string? refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Fail("A refresh token is required.");
        }

        var presented = refreshToken.Trim();
        var hash = CoreUserSession.Hash(presented);
        var session = await _db.UserSessions
            .FirstOrDefaultAsync(row => row.RefreshTokenHash == hash, cancellationToken);

        if (session is null || !session.Matches(presented))
        {
            return Fail(InvalidMessage);
        }

        var now = _clock.UtcNow;

        if (!session.IsLive(now))
        {
            if (session.RevokedAt is not null)
            {
                await RevokeAllAsync(session.UserType, session.SubjectId, "reuse-detected", cancellationToken);
                await _db.SaveChangesAsync(cancellationToken);
            }

            return Fail(InvalidMessage);
        }

        var grant = await StartAsync(session.UserType, session.SubjectId, cancellationToken);

        session.HandOver(grant.SessionId, now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<RefreshedSession>.Ok(
            new RefreshedSession(session.UserType, session.SubjectId, grant));
    }

    /// <summary>
    /// Ends a session and kills the bearer token that opened it. The jti is denylisted only until its own
    /// exp, because after that the token would be refused anyway and the row would be dead weight.
    /// </summary>
    public async Task<LogoutOutcome> LogoutAsync(
        string? refreshToken,
        string? tokenId,
        DateTimeOffset? accessTokenExpiresAt,
        UserType userType,
        Guid subjectId,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        CoreUserSession? session = null;

        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var presented = refreshToken.Trim();
            var hash = CoreUserSession.Hash(presented);

            session = await _db.UserSessions
                .FirstOrDefaultAsync(row => row.RefreshTokenHash == hash, cancellationToken);

            if (session is not null && !session.Matches(presented))
            {
                session = null;
            }
        }

        session?.Revoke(now, "logout");

        if (!string.IsNullOrWhiteSpace(tokenId)
            && accessTokenExpiresAt is not null
            && accessTokenExpiresAt > now)
        {
            await DenyAsync(tokenId, userType, subjectId, accessTokenExpiresAt.Value, "logout", now, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return new LogoutOutcome(session?.SessionId, accessTokenExpiresAt);
    }

    /// <summary>
    /// Revokes every live session of a principal: deactivation, a password change and a detected replay all
    /// need it. The caller owns <c>SaveChanges</c>.
    /// </summary>
    public async Task<int> RevokeAllAsync(
        UserType userType,
        Guid subjectId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var live = await _db.UserSessions
            .Where(row => row.UserType == userType && row.SubjectId == subjectId && row.RevokedAt == null)
            .ToArrayAsync(cancellationToken);

        foreach (var session in live)
        {
            session.Revoke(now, reason);
        }

        return live.Length;
    }

    /// <summary>Denylists a jti. Idempotent: denylisting the same token twice is a no-op.</summary>
    public async Task DenyAsync(
        string tokenId,
        UserType userType,
        Guid subjectId,
        DateTimeOffset expiresAt,
        string reason,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        if (await _db.TokenDenylist.AnyAsync(entry => entry.TokenId == tokenId, cancellationToken))
        {
            return;
        }

        _db.TokenDenylist.Add(CoreTokenDenylist.Deny(tokenId, userType, subjectId, expiresAt, at, reason));
    }

    /// <summary>The hook the shared JWT validation calls on every authenticated request.</summary>
    public Task<bool> IsRevokedAsync(string tokenId, CancellationToken cancellationToken = default) =>
        _db.TokenDenylist.AsNoTracking().AnyAsync(entry => entry.TokenId == tokenId, cancellationToken);

    /// <summary>
    /// Sweeps the rows that can no longer matter. A session is kept one day past its expiry so a replay of
    /// a just-expired token is still recognised as a replay rather than as an unknown token. The rows are
    /// loaded and removed rather than deleted with <c>ExecuteDelete</c>, so the sweep behaves the same on
    /// every provider the tests run against.
    /// </summary>
    public async Task PruneAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var deadTokens = await _db.TokenDenylist
            .Where(entry => entry.ExpiresAt <= now)
            .ToArrayAsync(cancellationToken);

        _db.TokenDenylist.RemoveRange(deadTokens);

        var horizon = now.AddDays(-1);

        var deadSessions = await _db.UserSessions
            .Where(row => row.ExpiresAt <= horizon)
            .ToArrayAsync(cancellationToken);

        _db.UserSessions.RemoveRange(deadSessions);
    }

    /// <summary>
    /// 32 bytes from the cryptographic RNG. The token carries no structure and is never derived from the
    /// subject: only its SHA-256 is stored, so the table itself cannot be replayed.
    /// </summary>
    private static string NewRefreshToken() =>
        RefreshPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    private static Result<RefreshedSession> Fail(string message) =>
        Result<RefreshedSession>.Fail(ErrorCodes.RefreshTokenInvalid, message);
}
