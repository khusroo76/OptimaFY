using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace OptimaFY.Core.Security;

public static class SecurityExtensions
{
    /// <summary>
    /// Registers bearer auth for users and the internal key scheme for services, plus the
    /// shared authorization policies. Must run before <c>UseAuthentication</c>/<c>UseAuthorization</c>.
    /// </summary>
    public static IServiceCollection AddOptimaFyAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        bool requireHttpsMetadata = false)
    {
        services.AddHttpContextAccessor();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(options => options.Validate(), "Jwt configuration is invalid: SigningKey must be at least 32 characters.")
            .ValidateOnStart();

        services.AddOptions<InternalApiKeyOptions>()
            .Bind(configuration.GetSection(InternalApiKeyOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey), "InternalAuth:ApiKey must be configured.")
            .ValidateOnStart();

        services.TryAddCurrentUser();

        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        if (!jwt.Validate())
        {
            throw new InvalidOperationException(
                $"Jwt:{JwtOptions.SectionName} is not configured correctly - SigningKey must be at least 32 characters.");
        }

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey));

        services.AddAuthentication(AuthSchemes.Jwt)
            .AddJwtBearer(AuthSchemes.Jwt, options =>
            {
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = requireHttpsMetadata;
                options.SaveToken = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = OptimaFyClaims.Name,
                    RoleClaimType = OptimaFyClaims.Role,
                };

                // Logout has to mean something on every host, so the check lives in the shared
                // validation rather than in one engine: a revoked jti fails here, before any endpoint
                // or permission policy runs. The denylist is optional - a host without sessions
                // registers nothing and a token keeps the old "valid until it expires" behaviour.
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var denylist = context.HttpContext.RequestServices.GetService<ITokenDenylist>();
                        var tokenId = context.Principal?.FindFirst(OptimaFyClaims.TokenId)?.Value;

                        if (denylist is null || string.IsNullOrEmpty(tokenId))
                        {
                            return;
                        }

                        if (await denylist.IsRevokedAsync(tokenId, context.HttpContext.RequestAborted))
                        {
                            context.Fail("token_revoked");
                        }
                    },
                };
            })
            .AddScheme<AuthenticationSchemeOptions, InternalApiKeyAuthenticationHandler>(
                AuthSchemes.Internal,
                _ => { });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.BusinessUser, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(Policies.InternalService, policy => policy
                .AddAuthenticationSchemes(AuthSchemes.Internal)
                .RequireAuthenticatedUser()
                .RequireClaim(OptimaFyClaims.Role, Roles.Internal))
            .AddPolicy(Policies.Applicant, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Applicant, Roles.Admin))
            .AddPolicy(Policies.ValidationAgent, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.ValidationAgent, Roles.Admin))
            .AddPolicy(Policies.QualityAssurance, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.ImtAgent, Roles.TeamLeader, Roles.Admin))
            .AddPolicy(Policies.CaseDeskRead, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.ValidationAgent, Roles.Admin, Roles.KeyAccountManager))
            .AddPolicy(Policies.Administrator, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin))
            .AddPolicy(Policies.Corporate, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Pro, Roles.Admin))
            .AddPermissionPolicies();

        return services;
    }

    /// <summary>
    /// Registers the HTTP-backed current user (falls back to the system identity when no request is in
    /// scope) so tests and background work can resolve <see cref="ICurrentUser"/> too.
    /// </summary>
    public static IServiceCollection TryAddCurrentUser(this IServiceCollection services)
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(ICurrentUser)))
        {
            return services;
        }

        services.AddHttpContextAccessor();

        services.AddScoped<ICurrentUser>(provider =>
        {
            var accessor = provider.GetService<IHttpContextAccessor>();
            var principal = accessor?.HttpContext?.User;

            return principal is null
                ? SystemCurrentUser.Instance
                : new HttpCurrentUser(principal);
        });

        return services;
    }
}
