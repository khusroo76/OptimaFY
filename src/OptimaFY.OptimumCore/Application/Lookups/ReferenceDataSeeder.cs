using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// Lays down the flat reference-data sets - document types, genders, marital statuses, languages - on start-up,
/// idempotently and in the same way <see cref="LookupSeeder"/> lays down the country and currency masters.
/// <para>
/// A row that already exists is left alone, so a rename, a reordering or a deactivation an administrator made is
/// never undone by a restart. That matters more here than for the masters: these sets are meant to be edited,
/// and a seeder that re-asserted its list would make the admin screen a lie.
/// </para>
/// </summary>
public sealed class ReferenceDataSeeder : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISystemClock _clock;
    private readonly ILogger<ReferenceDataSeeder> _logger;

    public ReferenceDataSeeder(
        IServiceScopeFactory scopeFactory,
        ISystemClock clock,
        ILogger<ReferenceDataSeeder> logger)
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

            var seeded = await SeedAsync(db, _clock.UtcNow, cancellationToken);

            if (seeded > 0)
            {
                _logger.LogInformation("Reference-data sets seeded: {Seeded} row(s).", seeded);
            }
        }
        catch (Exception exception)
        {
            // These sets are data, not schema: a failed seed must not stop the service from starting,
            // because the administrator can add the missing row through the reference-data routes.
            _logger.LogWarning(exception, "Reference-data seed skipped: the item table could not be read");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Inserts only what is missing, set by set, and returns how many rows were added. Public so a test can seed a
    /// fresh database without starting the host.
    /// </summary>
    public static async Task<int> SeedAsync(
        OptimumCoreDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var seeded = 0;

        seeded += await SeedSetAsync(
            db, ReferenceDataSets.DocumentTypes, ReferenceDataSeed.DocumentTypes, now, cancellationToken);

        seeded += await SeedSetAsync(
            db, ReferenceDataSets.IdentityDocumentTypes, ReferenceDataSeed.IdentityDocumentTypes, now, cancellationToken);

        seeded += await SeedSetAsync(
            db, ReferenceDataSets.Genders, ReferenceDataSeed.Genders, now, cancellationToken);

        seeded += await SeedSetAsync(
            db, ReferenceDataSets.MaritalStatuses, ReferenceDataSeed.MaritalStatuses, now, cancellationToken);

        seeded += await SeedSetAsync(
            db, ReferenceDataSets.Languages, ReferenceDataSeed.Languages, now, cancellationToken);

        if (seeded > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return seeded;
    }

    private static async Task<int> SeedSetAsync(
        OptimumCoreDbContext db,
        string setCode,
        (string Code, string LabelEn, string? LabelAr, int Order)[] rows,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var codes = rows.Select(row => row.Code).ToArray();

        var known = await db.ReferenceDataItems
            .Where(item => item.SetCode == setCode && codes.Contains(item.Code))
            .Select(item => item.Code)
            .ToArrayAsync(cancellationToken);

        var seeded = 0;

        foreach (var (code, labelEn, labelAr, order) in rows)
        {
            if (known.Contains(code, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            db.ReferenceDataItems.Add(ReferenceDataItem.Create(
                setCode, code, labelEn, now, labelAr, displayOrder: order, isSeeded: true, createdBy: "system"));

            seeded++;
        }

        return seeded;
    }
}
