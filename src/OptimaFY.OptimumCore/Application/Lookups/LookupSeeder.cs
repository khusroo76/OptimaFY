using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// Lays down the country and currency masters on start-up, idempotently (decision 11). A row that already
/// exists is left exactly as it is, so an operator's rename or a deactivation is never undone by a restart;
/// only a missing row is inserted. That is what lets a fresh database create a client on day one.
/// </summary>
public sealed class LookupSeeder : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISystemClock _clock;
    private readonly ILogger<LookupSeeder> _logger;

    public LookupSeeder(
        IServiceScopeFactory scopeFactory,
        ISystemClock clock,
        ILogger<LookupSeeder> logger)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>();

            var (countries, currencies) = await SeedAsync(db, _clock.UtcNow, cancellationToken);

            if (countries + currencies > 0)
            {
                _logger.LogInformation(
                    "Reference data seeded: {Countries} country(ies), {Currencies} currency(ies).",
                    countries,
                    currencies);
            }
        }
        catch (Exception exception)
        {
            // Reference data is data, not schema: a failed seed must not stop the service from starting,
            // because the administrator can add the missing row through the lookup routes.
            _logger.LogWarning(exception, "Reference-data seed skipped: the master tables could not be read");
        }
    }

    public static async Task<(int Countries, int Currencies)> SeedAsync(
        OptimumCoreDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var countryCodes = LookupSeed.Countries.Select(country => country.Code).ToArray();

        var knownCountries = await db.Countries
            .Where(country => countryCodes.Contains(country.Code))
            .Select(country => country.Code)
            .ToArrayAsync(cancellationToken);

        var newCountries = 0;

        foreach (var (code, nameEn, nameAr, phoneCode) in LookupSeed.Countries)
        {
            if (knownCountries.Contains(code, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            db.Countries.Add(Country.Create(code, nameEn, now, nameAr, phoneCode));
            newCountries++;
        }

        var currencyCodes = LookupSeed.Currencies.Select(currency => currency.Code).ToArray();

        var knownCurrencies = await db.Currencies
            .Where(currency => currencyCodes.Contains(currency.Code))
            .Select(currency => currency.Code)
            .ToArrayAsync(cancellationToken);

        var newCurrencies = 0;

        foreach (var (code, nameEn, nameAr, symbol, decimalPlaces) in LookupSeed.Currencies)
        {
            if (knownCurrencies.Contains(code, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            db.Currencies.Add(Currency.Create(code, nameEn, now, decimalPlaces, nameAr, symbol));
            newCurrencies++;
        }

        if (newCountries + newCurrencies > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return (newCountries, newCurrencies);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
