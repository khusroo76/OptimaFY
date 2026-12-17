using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application;

public sealed record TokenResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    string Subject,
    IReadOnlyList<string> Roles,
    string TokenId);

/// <summary>
/// Issues the access tokens the other services validate. Claims follow <see cref="OptimaFyClaims"/>:
/// sub, name, one role claim per slug and the derived actor, so no service has to guess.
/// </summary>
public sealed class TokenService
{
    private readonly JwtOptions _options;
    private readonly ISystemClock _clock;

    /// <summary>
    /// The clock is injected rather than read from <see cref="DateTimeOffset.UtcNow"/> so the token lifetime
    /// and the session lifetime it is paired with are measured by the same clock.
    /// </summary>
    public TokenService(IOptions<JwtOptions> options, ISystemClock clock)
    {
        _options = options.Value;
        _clock = clock;
    }

    public TokenResponse Issue(
        UserType userType,
        Guid subjectId,
        string subjectName,
        IReadOnlyCollection<string> roles,
        IReadOnlyCollection<string> permissions,
        CaseActor actor,
        string? branch = null,
        string? customerId = null,
        IReadOnlyCollection<string>? corporatePermissions = null)
    {
        var tokenId = Guid.NewGuid().ToString();

        var claims = new List<Claim>
        {
            new(OptimaFyClaims.TokenId, tokenId),
            new(OptimaFyClaims.UserType, userType.ToString()),
            new(OptimaFyClaims.Subject, subjectId.ToString()),
            new(OptimaFyClaims.Name, subjectName),
            new(OptimaFyClaims.Actor, actor.ToString()),
        };

        claims.AddRange(roles.Select(role => new Claim(OptimaFyClaims.Role, role)));
        claims.AddRange(permissions.Select(permission => new Claim(OptimaFyClaims.Permission, permission)));
        claims.AddRange((corporatePermissions ?? []).Select(code => new Claim(OptimaFyClaims.CorporatePermission, code)));

        if (!string.IsNullOrWhiteSpace(branch))
        {
            claims.Add(new Claim(OptimaFyClaims.Branch, branch));
        }

        if (!string.IsNullOrWhiteSpace(customerId))
        {
            claims.Add(new Claim(OptimaFyClaims.CustomerId, customerId));
        }

        var now = _clock.UtcNow;
        var expiresAt = now.AddMinutes(_options.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);

        return new TokenResponse(
            token, "Bearer", expiresAt, subjectId.ToString(), roles.ToArray(), tokenId);
    }
}
