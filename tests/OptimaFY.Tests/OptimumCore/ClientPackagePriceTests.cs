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
/// Per-currency pricing (decision 13): one amount per currency per package, updated in place, with no
/// conversion anywhere. Plus the two trails that must never merge and the reference-data seed that must
/// never overwrite what an operator changed.
/// </summary>
public sealed class ClientPackagePriceTests
{
    [Fact]
    public async Task A_package_carries_one_amount_per_currency()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        var packages = await harness.ReadAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .ListAsync(client.Id));

        Assert.True(packages.IsSuccess, packages.Error?.Message);
        var package = Assert.Single(packages.Value);

        Assert.Equal("Authored", package.Origin);
        Assert.Equal(["SALARY"], package.CheckCodes);
        Assert.Equal(2, package.Prices.Count);

        var sar = package.Prices.Single(price => price.CurrencyCode == "SAR");
        var kwd = package.Prices.Single(price => price.CurrencyCode == "KWD");

        Assert.Equal(500m, sar.Amount);
        Assert.Equal((byte)2, sar.DecimalPlaces);
        Assert.Equal(40m, kwd.Amount);
        Assert.Equal((byte)3, kwd.DecimalPlaces);
    }

    [Fact]
    public async Task Repricing_a_currency_updates_the_row_instead_of_adding_one()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        var packageId = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id)
            .Select(row => row.Id)
            .SingleAsync());

        var repriced = await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .SetPriceAsync(client.Id, packageId, "SAR", new SetClientPackagePriceRequest(550m)));

        Assert.True(repriced.IsSuccess, repriced.Error?.Message);
        Assert.Equal(2, repriced.Value.Prices.Count);
        Assert.Equal(550m, repriced.Value.Prices.Single(price => price.CurrencyCode == "SAR").Amount);

        var rows = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientPackagePrices.AsNoTracking()
            .CountAsync(price => price.ClientPackageId == packageId));

        Assert.Equal(2, rows);
    }

    [Fact]
    public async Task The_last_currency_cannot_be_removed()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        var packageId = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id)
            .Select(row => row.Id)
            .SingleAsync());

        var removed = await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .RemovePriceAsync(client.Id, packageId, "KWD"));

        Assert.True(removed.IsSuccess, removed.Error?.Message);
        Assert.Single(removed.Value.Prices);

        var last = await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .RemovePriceAsync(client.Id, packageId, "SAR"));

        Assert.True(last.IsFailure);
        Assert.Equal(ErrorCodes.ClientPackagePriceMissing, last.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(last.Error.Code));
    }

    [Fact]
    public async Task An_inactive_currency_cannot_be_priced()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        await harness.WriteAsync(services => services
            .GetRequiredService<LookupAdmin>()
            .SetCurrencyActiveAsync("KWD", active: false));

        var packageId = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id)
            .Select(row => row.Id)
            .SingleAsync());

        var priced = await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .SetPriceAsync(client.Id, packageId, "KWD", new SetClientPackagePriceRequest(45m)));

        Assert.True(priced.IsFailure);
        Assert.Equal(ErrorCodes.CurrencyInactive, priced.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(priced.Error.Code));
    }

    [Fact]
    public async Task The_client_audit_trail_is_separate_from_the_staff_trail()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .SubmitAsync(client.Id));

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .ApproveAsync(client.Id));

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .PublishAsync(client.Id));

        // A re-price after the release: it must land on the client's trail, not the staff one.
        var packageId = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id)
            .Select(row => row.Id)
            .SingleAsync());

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .SetPriceAsync(client.Id, packageId, "SAR", new SetClientPackagePriceRequest(610m)));

        var clientAudit = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientAudit.AsNoTracking()
            .Where(entry => entry.ClientId == client.Id)
            .ToArrayAsync());

        Assert.NotEmpty(clientAudit);
        Assert.All(clientAudit, entry => Assert.Equal(client.Id, entry.ClientId));
        Assert.Contains(clientAudit, entry => entry.Action == ClientAuditActions.PackageAuthored);
        Assert.Contains(clientAudit, entry => entry.Action == ClientAuditActions.OnboardingPublished);
        Assert.Contains(clientAudit, entry => entry.Action == ClientAuditActions.PriceSet);

        // The staff trail records what people did to the platform, never these client-scoped lines.
        var staffActions = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.AsNoTracking()
            .Select(entry => entry.Action)
            .ToArrayAsync());

        Assert.DoesNotContain(ClientAuditActions.OnboardingPublished, staffActions);
        Assert.DoesNotContain(ClientAuditActions.PackageAuthored, staffActions);
        Assert.DoesNotContain(ClientAuditActions.PriceSet, staffActions);
    }

    [Fact]
    public async Task Seeding_the_reference_data_twice_adds_nothing_the_second_time()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var first = await harness.SeedLookupsAsync();
        var second = await harness.SeedLookupsAsync();

        Assert.Equal(LookupSeed.Countries.Length, first.Countries);
        Assert.Equal(LookupSeed.Currencies.Length, first.Currencies);
        Assert.Equal(0, second.Countries);
        Assert.Equal(0, second.Currencies);

        var stored = await harness.ReadAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var countries = await db.Countries.AsNoTracking().CountAsync();
            var currencies = await db.Currencies.AsNoTracking().CountAsync();

            return (countries, currencies);
        });

        Assert.Equal(LookupSeed.Countries.Length, stored.countries);
        Assert.Equal(LookupSeed.Currencies.Length, stored.currencies);
    }

    [Fact]
    public async Task The_report_counts_the_record_it_reads()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await ClientOnboardingFixture.PrepareAsync(harness);

        var report = await harness.ReadAsync(services => services
            .GetRequiredService<ClientReports>()
            .OverviewAsync());

        Assert.Equal(1, report.Total);
        Assert.Equal(1, report.Draft);
        Assert.Equal(0, report.Published);
        Assert.Equal(1, report.ActivePackages);
        Assert.Equal(2, report.PricedCurrencies);
    }
}
