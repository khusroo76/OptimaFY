using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Lookups;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Snapshot on use, for a client's country: the code stays the key, and the label is frozen from the master the day
/// it was chosen. A later rename or deactivation in the master cannot rewrite the client's address block - and,
/// because the row is registered as held, cannot delete the country out from under it either.
/// </summary>
public sealed class ClientCountrySnapshotTests
{
    [Fact]
    public async Task Choosing_a_country_freezes_the_master_row_and_registers_the_usage()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedLookupsAsync();

        var client = await harness.CreateClientAsync("ACME");
        var placed = await harness.SetClientCountryAsync(client.Id, "SA");

        Assert.Equal("SA", placed.CountryCode);

        var snapshot = CountrySnapshot.FromJson(placed.CountrySnapshotJson);

        Assert.NotNull(snapshot);
        Assert.Equal("SA", snapshot.Code);
        Assert.Equal("Saudi Arabia", snapshot.LabelEn);
        Assert.Equal("966", snapshot.PhoneCode);
        Assert.Equal(OptimumCoreHarness.Now, snapshot.CapturedAt);

        var usage = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataUsageLog>()
            .ListAsync(ReferenceDataSets.Countries, "SA"));

        var holder = Assert.Single(usage);

        Assert.Equal(ReferenceDataUsedBy.Client, holder.UsedByType);
        Assert.Equal(client.Id, holder.UsedById);
        Assert.Equal("ACME", holder.UsedByLabel);

        // Which is what makes the master row undeletable, and undeactivatable, while the client sits in it.
        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .SetActiveAsync(ReferenceDataSets.Countries, "SA", active: false));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.LookupInUse, refused.Error!.Code);
    }

    [Fact]
    public async Task Renaming_the_master_does_not_rewrite_a_client_already_placed()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedLookupsAsync();

        var client = await harness.CreateClientAsync("ACME");

        await harness.SetClientCountryAsync(client.Id, "SA");

        var renamed = await harness.WriteAsync(services => services
            .GetRequiredService<LookupAdmin>()
            .UpdateCountryAsync("SA", new UpdateCountryRequest("Kingdom of Saudi Arabia", "966")));

        Assert.True(renamed.IsSuccess, renamed.Error?.Message);

        var reread = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(entity => entity.Id == client.Id));

        Assert.Equal(
            "Saudi Arabia",
            CountrySnapshot.FromJson(reread.CountrySnapshotJson)!.LabelEn);

        // The master itself did change, which is the point: the client keeps the label it was registered under.
        var master = await harness.ReadAsync(services => services
            .GetRequiredService<LookupAdmin>()
            .ListCountriesAsync(includeInactive: false));

        Assert.Equal(
            "Kingdom of Saudi Arabia",
            master.Value.Single(country => country.Code == "SA").NameEn);
    }

    [Fact]
    public async Task Moving_country_releases_the_old_row_and_an_unknown_code_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedLookupsAsync();

        var client = await harness.CreateClientAsync("ACME");

        await harness.SetClientCountryAsync(client.Id, "SA");

        var unknown = await harness.WriteAsync(services => services
            .GetRequiredService<ClientAdmin>()
            .SetCountryAsync(client.Id, "ZZ"));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.CountryNotFound, unknown.Error!.Code);

        await harness.SetClientCountryAsync(client.Id, "AE");

        var sa = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataUsageLog>()
            .ListAsync(ReferenceDataSets.Countries, "SA"));

        var ae = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataUsageLog>()
            .ListAsync(ReferenceDataSets.Countries, "AE"));

        Assert.Empty(sa);
        Assert.Single(ae);
    }
}
