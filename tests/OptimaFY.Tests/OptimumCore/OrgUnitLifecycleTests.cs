using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// H9-H12: deactivation is blocked by active children and members, reactivation needs an active
/// parent, a leader must be an active member, and a user owns at most one unit.
/// </summary>
public sealed class OrgUnitLifecycleTests
{
    private static Task<Result<UserResponse>> RegisterAsync(IServiceProvider services, string code, Guid? unitId) =>
        services.GetRequiredService<UserAdmin>().RegisterAsync(new RegisterUserRequest(
            code, $"{code.ToLowerInvariant()}@optimafy.local", code, "HQ", [Roles.ValidationAgent], unitId));

    [Fact]
    public async Task Deactivation_is_blocked_by_an_active_child()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[2].Id, false));

        Assert.Equal(ErrorCodes.OrgUnitHasChildren, result.Error!.Code);
    }

    [Fact]
    public async Task Deactivation_is_blocked_by_an_active_member_until_they_are_deactivated()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var user = await harness.WriteAsync(services => RegisterAsync(services, "EMP-3003", units[3].Id));

        Assert.True(user.IsSuccess, user.Error?.Message);

        var blocked = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[3].Id, false));

        Assert.Equal(ErrorCodes.OrgUnitHasMembers, blocked.Error!.Code);

        await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().DeactivateAsync(user.Value.Id));

        var allowed = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[3].Id, false));

        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
        Assert.False(allowed.Value.IsActive);
    }

    [Fact]
    public async Task Reactivation_requires_an_active_parent()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        await harness.WriteAsync(async services =>
        {
            var service = services.GetRequiredService<OrgUnitService>();
            await service.SetActiveAsync(units[3].Id, false);
            await service.SetActiveAsync(units[2].Id, false);
        });

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[3].Id, true));

        Assert.Equal(ErrorCodes.OrgUnitInactive, result.Error!.Code);

        await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[2].Id, true));

        var activated = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[3].Id, true));

        Assert.True(activated.IsSuccess, activated.Error?.Message);
        Assert.True(activated.Value.IsActive);
    }

    [Fact]
    public async Task A_leader_must_be_an_active_member_of_the_unit()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var outsider = await harness.WriteAsync(services => RegisterAsync(services, "EMP-4004", units[2].Id));
        var member = await harness.WriteAsync(services => RegisterAsync(services, "EMP-5005", units[3].Id));

        Assert.True(outsider.IsSuccess, outsider.Error?.Message);
        Assert.True(member.IsSuccess, member.Error?.Message);

        var rejected = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().UpdateAsync(
                units[3].Id, new UpdateOrgUnitRequest("Team One", outsider.Value.Id)));

        Assert.Equal(ErrorCodes.OrgUnitLeaderNotMember, rejected.Error!.Code);

        var accepted = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().UpdateAsync(
                units[3].Id, new UpdateOrgUnitRequest("Team One", member.Value.Id)));

        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
        Assert.Equal(member.Value.Id, accepted.Value.LeaderAgentId);
        Assert.Equal(1, accepted.Value.MemberCount);
    }

    [Fact]
    public async Task Counts_report_direct_members_and_children()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        await harness.WriteAsync(async services =>
        {
            await RegisterAsync(services, "EMP-6006", units[3].Id);
            await RegisterAsync(services, "EMP-7007", units[3].Id);
            await RegisterAsync(services, "EMP-8008", units[2].Id);
        });

        var team = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().GetAsync(units[3].Id));

        var department = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().GetAsync(units[2].Id));

        Assert.Equal(2, team.Value.MemberCount);
        Assert.Equal(0, team.Value.ChildCount);
        Assert.Equal(1, department.Value.MemberCount);
        Assert.Equal(1, department.Value.ChildCount);
    }
}
