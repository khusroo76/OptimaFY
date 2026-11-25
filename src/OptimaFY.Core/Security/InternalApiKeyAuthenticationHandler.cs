using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Domain.Cases;

namespace OptimaFY.Core.Security;

/// <summary>
/// Authenticates machine-to-machine calls with a shared key. The key is compared in constant
/// time so the endpoint cannot be probed byte by byte.
/// </summary>
public sealed class InternalApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly InternalApiKeyOptions _keys;

    public InternalApiKeyAuthenticationHandler(
        IOptionsMonitor<InternalApiKeyOptions> keys,
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
        _keys = keys.CurrentValue;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(_keys.HeaderName, out var provided)
            || string.IsNullOrWhiteSpace(provided.ToString()))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!IsMatch(provided.ToString(), _keys.ApiKey))
        {
            Logger.LogWarning("Rejected internal request to {Path}: invalid API key", Request.Path);
            return Task.FromResult(AuthenticateResult.Fail("Invalid internal API key."));
        }

        var claims = new[]
        {
            new Claim(OptimaFyClaims.Subject, Guid.Empty.ToString()),
            new Claim(OptimaFyClaims.Name, "internal-service"),
            new Claim(OptimaFyClaims.Role, Roles.Internal),
            new Claim(OptimaFyClaims.Actor, nameof(CaseActor.System)),
        };

        var identity = new ClaimsIdentity(
            claims,
            AuthSchemes.Internal,
            OptimaFyClaims.Name,
            OptimaFyClaims.Role);

        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), AuthSchemes.Internal)));
    }

    private static bool IsMatch(string provided, string expected)
    {
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);

        return providedBytes.Length == expectedBytes.Length
               && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }
}
