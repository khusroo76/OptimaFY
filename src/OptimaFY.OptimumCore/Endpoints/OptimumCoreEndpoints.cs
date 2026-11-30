using Microsoft.AspNetCore.Routing;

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

        return endpoints;
    }
}
