using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;

namespace OptimaFY.Core.Security;

/// <summary>
/// Turns <see cref="Permissions"/> codes into authorization policies. A token carries one
/// <c>permission</c> claim per permission its roles grant, so a policy check is a claim lookup
/// rather than a database round-trip. The administrator role passes every permission check, so a
/// mis-seeded grant cannot lock the platform out.
/// </summary>
public static class PermissionPolicies
{
    public static AuthorizationBuilder AddPermissionPolicies(this AuthorizationBuilder builder)
    {
        foreach (var permission in Permissions.All)
        {
            builder.AddPolicy(Permissions.Policy(permission), policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context => Grants(context.User, permission)));
        }

        return builder;
    }

    /// <summary>Requires one permission on an endpoint (in addition to a valid bearer token).</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.RequireAuthorization(Permissions.Policy(permission));

        return builder;
    }

    internal static bool Grants(ClaimsPrincipal user, string permission) =>
        user.HasClaim(OptimaFyClaims.Permission, permission) || user.IsInRole(Roles.Admin);
}
