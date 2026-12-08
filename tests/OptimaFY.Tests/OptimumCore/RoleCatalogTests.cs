using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Grants are data (Phase 1 step 3): the catalogue ships as HasData, an administrator widens a
/// bundle through the API, and the administrator role stays immutable so the platform cannot be
/// locked out of its own configuration.
/// </summary>
public sealed class RoleCatalogTests
{
    [Fact]
    public async Task Seed_ships_every_role_and_permission()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var (roles, permissions) = await harness.ReadAsync(async services =>
        {
            var catalog = services.GetRequiredService<RoleCatalogService>();

            return (await catalog.ListAsync(), await catalog.ListPermissionsAsync());
        });

        Assert.Equal(AccessCatalog.RoleDefinitions.Length, roles.Count);
        Assert.Equal(Permissions.All.Length, permissions.Count);

        var admin = Assert.Single(roles, role => role.Code == Roles.Admin);
        Assert.Equal(
            Permissions.All.OrderBy(code => code, StringComparer.Ordinal),
            admin.Permissions.OrderBy(code => code, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Validation_agent_holds_read_only_grants()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var roles = await harness.ReadAsync(services =>
            services.GetRequiredService<RoleCatalogService>().ListAsync());

        var agent = Assert.Single(roles, role => role.Code == Roles.ValidationAgent);

        Assert.Equal(
            [Permissions.ClientsRead, Permissions.LookupsRead, Permissions.OrgRead, Permissions.UsersRead],
            agent.Permissions);
    }

    [Fact]
    public async Task Unknown_permission_is_rejected_and_nothing_is_written()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<RoleCatalogService>().UpsertAsync(
                "reviewer",
                new UpsertRoleRequest("Reviewer", "Reviews cases", [Permissions.UsersRead, "cases.destroy"])));

        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);

        var roles = await harness.ReadAsync(services =>
            services.GetRequiredService<RoleCatalogService>().ListAsync());

        Assert.DoesNotContain(roles, role => role.Code == "reviewer");
    }

    [Fact]
    public async Task A_custom_role_is_created_with_its_bundle_and_audited()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<RoleCatalogService>().UpsertAsync(
                " Reviewer ",
                new UpsertRoleRequest("Reviewer", "Reviews cases", [Permissions.UsersRead, Permissions.AuditRead])));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("reviewer", result.Value.Code);
        Assert.False(result.Value.IsSystem);
        Assert.Equal([Permissions.AuditRead, Permissions.UsersRead], result.Value.Permissions);

        var audit = await harness.ReadAsync(services =>
            services.GetRequiredService<UserAuditLog>().ListAsync(
                AuditEntityTypes.Role, null, UserAuditActions.RoleCreated,
                new PageRequest(1, 10)));

        Assert.Single(audit.Items);
        Assert.Equal(TestCurrentUser.Administrator.SubjectName, audit.Items[0].ActorName);
    }

    [Fact]
    public async Task System_administrator_bundle_is_immutable()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<RoleCatalogService>().UpsertAsync(
                Roles.Admin,
                new UpsertRoleRequest("Administrator", "Trying to narrow it", [Permissions.UsersRead])));

        Assert.Equal(ErrorCodes.RoleImmutable, result.Error!.Code);

        var grants = await harness.ReadAsync(async services =>
            await services.GetRequiredService<OptimumCoreDbContext>().RolePermissions
                .CountAsync(grant => grant.RoleCode == Roles.Admin));

        Assert.Equal(Permissions.All.Length, grants);
    }

    [Fact]
    public async Task Widening_a_bundle_changes_the_permissions_the_roles_grant()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.WriteAsync(services =>
            services.GetRequiredService<RoleCatalogService>().UpsertAsync(
                Roles.ImtAgent,
                new UpsertRoleRequest("IMT Agent", "QA desk", [Permissions.UsersRead, Permissions.AuditRead])));

        var permissions = await harness.ReadAsync(services =>
            services.GetRequiredService<RoleCatalogService>()
                .PermissionsForRolesAsync([Roles.ImtAgent]));

        Assert.Equal([Permissions.AuditRead, Permissions.UsersRead], permissions);
    }
}
