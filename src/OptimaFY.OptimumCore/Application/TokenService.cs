using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;

namespace OptimaFY.OptimumCore.Application;

public sealed record TokenResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    string Subject,
    IReadOnlyList<string> Roles);

/// <summary>
/// Issues the access tokens the other services validate. Claims follow <see cref="OptimaFyClaims"/>:
/// sub, name, one role claim per slug and the derived actor, so no service has to guess.
/// </summary>
public sealed class TokenService
{
    private readonly JwtOptions _options;

    public TokenService(IOptions<JwtOptions> options) => _options = options.Value;

    public TokenResponse Issue(
        Guid subjectId,
        string subjectName,
        IReadOnlyCollection<string> roles,
        IReadOnlyCollection<string> permissions,
        CaseActor actor,
        string? branch = null)
    {
        var claims = new List<Claim>
        {
            new(OptimaFyClaims.Subject, subjectId.ToString()),
            new(OptimaFyClaims.Name, subjectName),
            new(OptimaFyClaims.Actor, actor.ToString()),
        };

        claims.AddRange(roles.Select(role => new Claim(OptimaFyClaims.Role, role)));
        claims.AddRange(permissions.Select(permission => new Claim(OptimaFyClaims.Permission, permission)));

        if (!string.IsNullOrWhiteSpace(branch))
        {
            claims.Add(new Claim(OptimaFyClaims.Branch, branch));
        }

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddMinutes(_options.ExpiryMinutes);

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

        return new TokenResponse(token, "Bearer", expiresAt, subjectId.ToString(), roles.ToArray());
    }
}
