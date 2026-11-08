using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Optify.Modules.Users.Domain;

namespace Optify.Modules.Users.Services;

/// <summary>
/// Issues signed JWT access tokens containing role, tenant, and state claims.
/// </summary>
public sealed class TokenService
{
    private readonly IConfiguration _config;

    /// <summary>
    /// Initializes a new instance of the <see cref="TokenService"/> class.
    /// </summary>
    /// <param name="config">The application configuration for JWT settings.</param>
    public TokenService(IConfiguration config) => _config = config;

    /// <summary>
    /// Creates a signed JWT containing sub, email, name, role, ClientId, and state claims.
    /// </summary>
    /// <param name="user">The authenticated user.</param>
    /// <param name="roles">The roles assigned to the user.</param>
    /// <returns>The serialized JWT string.</returns>

    public string CreateAccessToken(ApplicationUser user, IList<string> roles)
    {
        var jwt = _config.GetSection("Jwt");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? ""),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("displayNameEn", user.DisplayNameEn ?? user.UserName ?? ""),
            new("userType", user.UserType.ToString()),
            new("mustChangePassword", user.MustChangePassword.ToString().ToLower())
        };

        if (!string.IsNullOrEmpty(user.ClientId))
        {
            claims.Add(new Claim("clientId", user.ClientId));
        }

        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(int.Parse(jwt["AccessTokenMinutes"] ?? "60")),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}