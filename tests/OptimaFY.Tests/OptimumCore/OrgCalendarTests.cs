using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// U1-U4: only an office carries a calendar, it is mandatory there, it is validated against the country
/// master and the working-week vocabulary, and the local window is echoed on UTC for the TAT clock.
/// </summary>
public sealed class OrgCalendarTests
{
    private static UnitCalendarRequest India(
        string country = "IN",
        string city = "Chennai",
        string[]? days = null,
        int startHour = 9,
        int endHour = 18,
        int offsetMinutes = 330) =>
        new(
            country,
            city,
            days ?? ["monday", "tuesday", "wednesday", "thursday", "friday"],
            new TimeOnly(startHour, 0),
            new TimeOnly(endHour, 0),
            offsetMinutes);

    [Fact]
    public async Task A_unit_cannot_be_created_without_a_calendar()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.RootAsync();

        var department = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("OPS", "Operations", root.Id)));

        Assert.True(department.IsSuccess, department.Error?.Message);

        var unit = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("IND", "India", department.Value.Id)));

        Assert.Equal(ErrorCodes.OrgUnitCalendarRequired, unit.Error!.Code);
    }

    [Fact]
    public async Task Only_an_office_may_carry_a_calendar()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.RootAsync();

        var department = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("OPS", "Operations", root.Id, India())));

        Assert.Equal(ErrorCodes.OrgUnitCalendarNotAllowed, department.Error!.Code);
    }

    [Fact]
    public async Task The_calendar_is_validated_against_the_country_master()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();

        var unknown = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("XXX", "Nowhere", chain[1].Id, India(country: "ZZ"))));

        Assert.Equal(ErrorCodes.CountryNotFound, unknown.Error!.Code);
    }

    [Fact]
    public async Task An_unreadable_working_day_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();

        var invalid = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("QAT", "Qatar", chain[1].Id, India(days: ["funday"]))));

        Assert.Equal(ErrorCodes.OrgUnitCalendarInvalid, invalid.Error!.Code);
    }

    [Fact]
    public async Task A_working_day_that_ends_before_it_starts_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();

        var invalid = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("QAT", "Qatar", chain[1].Id,
                    India(startHour: 18, endHour: 9))));

        Assert.Equal(ErrorCodes.OrgUnitCalendarInvalid, invalid.Error!.Code);
    }

    [Fact]
    public async Task The_window_is_echoed_locally_and_on_utc()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var india = chain[2];

        var read = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().GetAsync(india.Id));

        Assert.True(read.IsSuccess, read.Error?.Message);

        var unit = read.Value;

        Assert.Equal("IN", unit.CountryCode);
        Assert.Equal("India", unit.CountryName);
        Assert.Equal("Chennai", unit.CityName);
        Assert.Equal(330, unit.GmtOffsetMinutes);
        Assert.Equal(new TimeOnly(9, 0), unit.WorkdayStart);
        Assert.Equal(new TimeOnly(18, 0), unit.WorkdayEnd);

        // 09:00-18:00 at GMT+5:30 is 03:30-12:30 UTC, which is what the TAT clock compares against.
        Assert.Equal(new TimeOnly(3, 30), unit.UtcWorkdayStart);
        Assert.Equal(new TimeOnly(12, 30), unit.UtcWorkdayEnd);
        Assert.Equal(["monday", "tuesday", "wednesday", "thursday", "friday"], unit.WorkingDays);
    }

    [Fact]
    public void Overrunning_the_day_wraps_instead_of_overflowing()
    {
        // 08:00-16:00 at GMT-5 is 13:00-21:00 UTC; the same day at GMT+10 is 22:00-06:00 UTC.
        Assert.Equal(
            (new TimeOnly(13, 0), new TimeOnly(21, 0)),
            OrgUnit.ToUtc(new TimeOnly(8, 0), new TimeOnly(16, 0), -300));

        Assert.Equal(
            (new TimeOnly(22, 0), new TimeOnly(6, 0)),
            OrgUnit.ToUtc(new TimeOnly(8, 0), new TimeOnly(16, 0), 600));
    }

    [Fact]
    public async Task Changing_the_calendar_is_audited()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var india = chain[2];

        var updated = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().UpdateAsync(
                india.Id,
                new UpdateOrgUnitRequest("India", null, India(startHour: 10, endHour: 19))));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(new TimeOnly(10, 0), updated.Value.WorkdayStart);

        var trail = await harness.ReadAsync(services =>
            services.GetRequiredService<OptimumCoreDbContext>().AuditEntries
                .Where(entry => entry.EntityId == india.Id)
                .Select(entry => entry.Action)
                .ToArrayAsync());

        Assert.Contains(UserAuditActions.OrgUnitCalendarChanged, trail);
    }

    [Fact]
    public async Task Only_an_office_is_a_seat_for_staff()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var department = chain[1];

        var agent = await harness.SeedAgentAsync("EMP-9101", [OptimaFY.Core.Security.Roles.ValidationAgent]);

        var rejected = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().AssignOrgUnitAsync(agent.Id, department.Id));

        Assert.Equal(ErrorCodes.OrgUnitNotSeat, rejected.Error!.Code);

        var accepted = await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().AssignOrgUnitAsync(agent.Id, chain[3].Id));

        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
    }
}
