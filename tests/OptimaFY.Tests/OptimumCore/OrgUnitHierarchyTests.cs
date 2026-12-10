using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// H1-H8: five levels, one root, level derived from the parent, immutable unique codes, no cycles,
/// and a materialised path that always matches the tree.
/// </summary>
public sealed class OrgUnitHierarchyTests
{
    [Fact]
    public async Task Root_is_created_once_and_a_second_root_is_rejected()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.RootAsync();
        var again = await harness.RootAsync();

        Assert.Equal(root.Id, again.Id);

        var competing = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().EnsureRootAsync("ALT", "Another root"));

        Assert.Equal(ErrorCodes.OrgUnitRootExists, competing.Error!.Code);
    }

    [Fact]
    public async Task Levels_and_paths_are_derived_from_the_parent()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        Assert.Equal(OrgUnitLevel.Organization, units[0].Level);
        Assert.Equal(OrgUnitLevel.Department, units[1].Level);
        Assert.Equal(OrgUnitLevel.Unit, units[2].Level);
        Assert.Equal(OrgUnitLevel.Team, units[3].Level);
        Assert.Equal("/HQ/OPS/IND/VAL/", units[3].Path);
    }

    [Fact]
    public async Task A_team_cannot_have_children()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().CreateAsync(
                new CreateOrgUnitRequest("EXTRA", "Sixth level", units[3].Id)));

        Assert.Equal(ErrorCodes.OrgUnitLevelInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task Codes_are_unique_regardless_of_case()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().CreateAsync(
                new CreateOrgUnitRequest(" ops ", "Duplicate department", units[0].Id)));

        Assert.Equal(ErrorCodes.OrgUnitCodeExists, result.Error!.Code);
    }

    [Fact]
    public async Task Creating_under_an_inactive_parent_is_rejected()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(units[3].Id, false));

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().CreateAsync(
                new CreateOrgUnitRequest("SUB", "Sub team", units[3].Id)));

        Assert.Equal(ErrorCodes.OrgUnitInactive, result.Error!.Code);
    }

    [Fact]
    public async Task Moving_a_unit_rewrites_the_whole_subtree()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var region = await harness.WriteAsync(async services =>
        {
            var created = await services.GetRequiredService<OrgUnitService>().CreateAsync(
                new CreateOrgUnitRequest("JED", "Jeddah", units[0].Id));

            Assert.True(created.IsSuccess, created.Error?.Message);

            return created.Value;
        });

        // A Unit, not a Department: only a node one level below its destination can move, so the test
        // moves the India office under a freshly created department and expects the subtree to follow.
        var moved = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().MoveAsync(units[2].Id, region.Id));

        Assert.True(moved.IsSuccess, moved.Error?.Message);

        var paths = await harness.ReadAsync(services =>
            services.GetRequiredService<OptimumCoreDbContext>().OrgUnits
                .OrderBy(unit => unit.Path)
                .Select(unit => unit.Path)
                .ToArrayAsync());

        Assert.Contains("/HQ/JED/IND/", paths);
        Assert.Contains("/HQ/JED/IND/VAL/", paths);
        Assert.DoesNotContain("/HQ/OPS/IND/", paths);
    }

    [Fact]
    public async Task A_unit_cannot_move_under_its_own_descendant()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().MoveAsync(units[1].Id, units[3].Id));

        Assert.Equal(ErrorCodes.OrgUnitCycle, result.Error!.Code);
    }

    [Fact]
    public async Task A_unit_cannot_move_across_levels()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().MoveAsync(units[2].Id, units[0].Id));

        Assert.Equal(ErrorCodes.OrgUnitLevelInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task The_root_cannot_be_moved()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var units = await harness.ChainAsync();

        var result = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().MoveAsync(units[0].Id, units[1].Id));

        Assert.Equal(ErrorCodes.OrgUnitLevelInvalid, result.Error!.Code);
    }
}
