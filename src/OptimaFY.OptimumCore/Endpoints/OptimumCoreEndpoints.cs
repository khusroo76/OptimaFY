using Microsoft.AspNetCore.Routing;
using OptimaFY.OptimumCore.Endpoints.V1;

namespace OptimaFY.OptimumCore.Endpoints;

public static class OptimumCoreEndpoints
{
    /// <summary>
    /// Every route OptimumCore owns. Modules add their own mapping extension and are called from here,
    /// so Program.cs stays a wiring list rather than a route table.
    /// </summary>
    public static IEndpointRouteBuilder MapOptimumCoreEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapTokenEndpoints();
        endpoints.MapAgentEndpoints();
        endpoints.MapUserEndpoints();
        endpoints.MapRoleEndpoints();
        endpoints.MapOrgUnitEndpoints();
        endpoints.MapAuditEndpoints();
        endpoints.MapInternalEndpoints();

        // The v1 surface: the same services behind the V1Envelope, which is what the SPA talks to.
        endpoints.MapV1UserEndpoints();
        endpoints.MapV1OrgUnitEndpoints();
        endpoints.MapV1TeamEndpoints();
        endpoints.MapV1RoleEndpoints();
        endpoints.MapV1AuditEndpoints();
        endpoints.MapV1ClientEndpoints();
        endpoints.MapV1ClientCheckEndpoints();
        endpoints.MapV1ClientPackageEndpoints();
        endpoints.MapV1ClientPersonalDataEndpoints();
        endpoints.MapV1OnboardingEndpoints();
        endpoints.MapV1LookupEndpoints();
        endpoints.MapV1ReferenceDataEndpoints();
        endpoints.MapV1DefinitionEndpoints();
        endpoints.MapV1ApplicantEndpoints();
        endpoints.MapV1CorporateEndpoints();
        endpoints.MapV1CorporateAdminEndpoints();

        return endpoints;
    }
}
