using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// A token carries the permission bundle its roles resolve to, which is what the permission policies
/// check. The catalogue is therefore the single place access is granted.
/// </summary>
public sealed class TokenPermissionTests
{
    private static string[] PermissionClaims(string accessToken) =>
        new JsonWebToken(accessToken).Claims
            .Where(claim => claim.Type == OptimaFyClaims.Permission)
            .Select(claim => claim.Value)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public async Task An_administrator_token_carries_every_permission()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var token = await harness.WriteAsync(async services =>
        {
            await services.GetRequiredService<UserAdmin>().RegisterAsync(new RegisterUserRequest(
                "EMP-8001", "admin@optimafy.local", "Administrator", "HQ", [Roles.Admin]));

            return await services.GetRequiredService<AgentDirectory>().IssueAgentTokenAsync("EMP-8001");
        });

        Assert.True(token.IsSuccess, token.Error?.Message);
        Assert.Equal(Permissions.All.OrderBy(code => code, StringComparer.Ordinal), PermissionClaims(token.Value.AccessToken));
    }

    [Fact]
    public async Task A_validation_agent_token_carries_only_its_bundle()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var token = await harness.WriteAsync(async services =>
        {
            await services.GetRequiredService<UserAdmin>().RegisterAsync(new RegisterUserRequest(
                "EMP-8002", "agent@optimafy.local", "Validation Agent", "HQ", [Roles.ValidationAgent]));

            return await services.GetRequiredService<AgentDirectory>().IssueAgentTokenAsync("EMP-8002");
        });

        Assert.True(token.IsSuccess, token.Error?.Message);
        Assert.Equal(
            [Permissions.ClientsRead, Permissions.LookupsRead, Permissions.OrgRead, Permissions.UsersRead],
            PermissionClaims(token.Value.AccessToken));
        Assert.Equal([Roles.ValidationAgent], token.Value.Roles);
    }

    [Fact]
    public async Task A_widened_bundle_reaches_the_next_token()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.WriteAsync(async services =>
        {
            await services.GetRequiredService<RoleCatalogService>().UpsertAsync(
                Roles.ImtAgent,
                new UpsertRoleRequest("IMT Agent", "QA desk", [Permissions.AuditRead]));

            await services.GetRequiredService<UserAdmin>().RegisterAsync(new RegisterUserRequest(
                "EMP-8003", "imt@optimafy.local", "IMT Agent", "HQ", [Roles.ImtAgent]));
        });

        var token = await harness.WriteAsync(services =>
            services.GetRequiredService<AgentDirectory>().IssueAgentTokenAsync("EMP-8003"));

        Assert.True(token.IsSuccess, token.Error?.Message);
        Assert.Equal([Permissions.AuditRead], PermissionClaims(token.Value.AccessToken));
    }
}
