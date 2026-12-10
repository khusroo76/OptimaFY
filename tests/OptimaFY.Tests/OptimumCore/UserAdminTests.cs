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
/// Phase 1 roster: role rows beside the denormalised cache, machine roles refused, paged reads with
/// search and filters, and an audit row for every privileged change.
/// </summary>
public sealed class UserAdminTests
{
    private static RegisterUserRequest Request(
        string code,
        string? email = null,
        string? name = null,
        Guid? unitId = null,
        params string[] roles) => new(
        code,
        email ?? $"{code.ToLowerInvariant()}@optimafy.local",
        name ?? code,
        "HQ",
        roles.Length == 0 ? [Roles.ValidationAgent] : roles,
        unitId);

    [Fact]
    public async Task Registration_writes_user_role_rows_and_the_denormalised_cache()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(
                Request("EMP-1001", roles: [Roles.TeamLeader, Roles.ValidationAgent])));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal([Roles.TeamLeader, Roles.ValidationAgent], result.Value.Roles);

        var rows = await harness.ReadAsync(services =>
            services.GetRequiredService<OptimumCoreDbContext>().UserRoles
                .Where(row => row.AgentId == result.Value.Id)
                .Select(row => row.RoleCode)
                .ToArrayAsync());

        Assert.Equal(
            [Roles.TeamLeader, Roles.ValidationAgent],
            rows.OrderBy(role => role, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Machine_roles_and_unknown_roles_are_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var machine = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(Request("EMP-1002", roles: [Roles.Internal])));

        var unknown = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(Request("EMP-1003", roles: ["super_user"])));

        Assert.Equal(ErrorCodes.ValidationFailed, machine.Error!.Code);
        Assert.Equal(ErrorCodes.ValidationFailed, unknown.Error!.Code);
        Assert.Equal(0, await harness.ReadAsync(services =>
            services.GetRequiredService<OptimumCoreDbContext>().Agents.CountAsync()));
    }

    [Fact]
    public async Task List_pages_searches_and_filters_by_role_and_unit()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        await harness.WriteAsync(async services =>
        {
            var admin = services.GetRequiredService<UserAdmin>();

            await admin.RegisterAsync(Request(
                "EMP-2001", "amal@optimafy.local", "Amal Saleh", units[3].Id, Roles.ValidationAgent));
            await admin.RegisterAsync(Request(
                "EMP-2002", "bandar@optimafy.local", "Bandar Ali", units[3].Id, Roles.ImtAgent));
            await admin.RegisterAsync(Request(
                "EMP-2003", "amani@optimafy.local", "Amani Nasser", units[2].Id, Roles.ValidationAgent));
        });

        var (firstPage, bySearch, byRole, byUnit) = await harness.ReadAsync(async services =>
        {
            var admin = services.GetRequiredService<UserAdmin>();

            return (
                await admin.ListAsync(null, null, null, false, new PageRequest(1, 2)),
                await admin.ListAsync("aman", null, null, false, new PageRequest(1, 10)),
                await admin.ListAsync(null, Roles.ValidationAgent, null, false, new PageRequest(1, 10)),
                await admin.ListAsync(null, null, units[3].Id, false, new PageRequest(1, 10)));
        });

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.Equal(2, firstPage.TotalPages);
        Assert.True(firstPage.HasNext);

        Assert.Equal(["EMP-2003"], bySearch.Items.Select(user => user.EmployeeCode));
        Assert.Equal(["EMP-2001", "EMP-2003"], byRole.Items.Select(user => user.EmployeeCode));
        Assert.Equal(["EMP-2001", "EMP-2002"], byUnit.Items.Select(user => user.EmployeeCode));
    }

    [Fact]
    public async Task A_duplicate_email_on_another_employee_code_is_a_conflict()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(Request("EMP-3001", "shared@optimafy.local")));

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(Request("EMP-3002", "shared@optimafy.local")));

        Assert.Equal(ErrorCodes.Conflict, result.Error!.Code);
    }

    [Fact]
    public async Task Deactivating_a_leader_is_blocked_until_the_unit_is_handed_over()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var leader = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(Request("EMP-4001", unitId: units[3].Id)));

        await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().UpdateAsync(
                units[3].Id, new UpdateOrgUnitRequest("Team One", leader.Value.Id)));

        var blocked = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().DeactivateAsync(leader.Value.Id));

        Assert.Equal(ErrorCodes.UserLeadsOrgUnit, blocked.Error!.Code);

        await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().UpdateAsync(
                units[3].Id, new UpdateOrgUnitRequest("Team One", null)));

        var deactivated = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().DeactivateAsync(leader.Value.Id));

        Assert.True(deactivated.IsSuccess, deactivated.Error?.Message);
        Assert.False(deactivated.Value.IsActive);
    }

    [Fact]
    public async Task Membership_assignment_moves_the_user_and_is_audited()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var user = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().RegisterAsync(Request("EMP-5001", unitId: units[3].Id)));

        await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().AssignOrgUnitAsync(user.Value.Id, units[2].Id));

        var (moved, audit) = await harness.ReadAsync(async services =>
        {
            var admin = services.GetRequiredService<UserAdmin>();

            return (
                await admin.GetAsync(user.Value.Id),
                await services.GetRequiredService<UserAuditLog>().ListAsync(
                    AuditEntityTypes.User, user.Value.Id, UserAuditActions.UserOrgUnitChanged,
                    new PageRequest(1, 10)));
        });

        Assert.Equal(units[2].Id, moved.Value.OrgUnitId);
        Assert.Single(audit.Items);
        Assert.Equal(TestCurrentUser.Administrator.SubjectName, audit.Items[0].ActorName);
    }
}