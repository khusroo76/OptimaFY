using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The standard tree ships with the platform the way the country master does: inserted when missing,
/// never overwritten, so an operator's rename or a moved branch survives a restart.
/// </summary>
public sealed class OrgStructureSeederTests
{
    [Fact]
    public async Task The_standard_tree_is_laid_down_once()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedLookupsAsync();
        await harness.RootAsync();

        var created = await harness.WriteAsync(services => OrgStructureSeeder.SeedAsync(
            services.GetRequiredService<OptimumCoreDbContext>(),
            OptimumCoreHarness.Now,
            CancellationToken.None));

        Assert.True(created > 0);

        var tree = await harness.ReadAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();

            return await db.OrgUnits.AsNoTracking()
                .OrderBy(unit => unit.Path)
                .ToArrayAsync();
        });

        Assert.Contains(tree, unit => unit.Code == "OPS" && unit.Level == OrgUnitLevel.Department);
        Assert.Contains(tree, unit => unit.Code == "FIN" && unit.Level == OrgUnitLevel.Department);
        Assert.Contains(tree, unit => unit.Code == "IT" && unit.Level == OrgUnitLevel.Department);

        // Every Operations office carries a real calendar, anchored to a country.
        var offices = tree.Where(unit => unit.Level == OrgUnitLevel.Unit).ToArray();

        Assert.NotEmpty(offices);
        Assert.All(offices, office =>
        {
            Assert.True(office.HasCalendar);
            Assert.False(string.IsNullOrWhiteSpace(office.CountryCode));
            Assert.False(string.IsNullOrWhiteSpace(office.WorkingDaysCsv));
        });

        // The operational teams hang under the Operations offices only.
        var teams = tree.Where(unit => unit.Level == OrgUnitLevel.Team).ToArray();

        Assert.NotEmpty(teams);
        Assert.All(teams, team => Assert.Contains("OPS-", team.Path));

        var again = await harness.WriteAsync(services => OrgStructureSeeder.SeedAsync(
            services.GetRequiredService<OptimumCoreDbContext>(),
            OptimumCoreHarness.Now,
            CancellationToken.None));

        Assert.Equal(0, again);
    }

    [Fact]
    public async Task A_missing_root_is_a_no_op()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedLookupsAsync();

        var created = await harness.WriteAsync(services => OrgStructureSeeder.SeedAsync(
            services.GetRequiredService<OptimumCoreDbContext>(),
            OptimumCoreHarness.Now,
            CancellationToken.None));

        Assert.Equal(0, created);
    }
}
