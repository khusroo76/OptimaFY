using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// Lays down the shape every deployment starts with: Operations / Finance / IT as departments, India /
/// UAE / KSA as offices under each, and the four operational teams under Operations. Idempotent and
/// insert-only, exactly like <c>LookupSeeder</c>: a row that exists is never touched, so an operator's
/// rename, a moved node or a hand-edited calendar survives a restart.
/// </summary>
/// <remarks>
/// It runs after <c>AccessBootstrap</c> (registration order decides) because the tree hangs off the root
/// that bootstrap creates. A missing country is skipped rather than fatal: a deployment that renamed its
/// country master can still start and seed its tree through the API.
/// </remarks>
public sealed class OrgStructureSeeder : IHostedService
{
    /// <summary>Departments, in the order the tree shows them.</summary>
    public static readonly (string Code, string Name)[] Departments =
    [
        ("OPS", "Operations"),
        ("FIN", "Finance"),
        ("IT", "Information Technology"),
    ];

    /// <summary>The three offices, each anchored to a country and a working week.</summary>
    public static readonly (string Country, string City, string[] Days, int StartHour, int EndHour, int OffsetMinutes)[]
        Offices =
    [
        ("IN", "Chennai", ["monday", "tuesday", "wednesday", "thursday", "friday"], 9, 18, 330),
        ("AE", "Dubai", ["monday", "tuesday", "wednesday", "thursday", "friday"], 9, 18, 240),
        ("SA", "Riyadh", ["sunday", "monday", "tuesday", "wednesday", "thursday"], 8, 17, 180),
    ];

    /// <summary>The working groups seeded inside every Operations office.</summary>
    public static readonly (string Code, string Name)[] Teams =
    [
        ("DATA", "Data Entry"),
        ("VAL", "Validation"),
        ("VER", "Verification"),
        ("KAM", "Key Account Management"),
    ];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISystemClock _clock;
    private readonly ILogger<OrgStructureSeeder> _logger;

    public OrgStructureSeeder(
        IServiceScopeFactory scopeFactory,
        ISystemClock clock,
        ILogger<OrgStructureSeeder> logger)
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

            var created = await SeedAsync(db, _clock.UtcNow, cancellationToken);

            if (created > 0)
            {
                _logger.LogInformation("Organisation structure seeded: {Count} node(s).", created);
            }
        }
        catch (Exception exception)
        {
            // The tree is data, not schema: a failed seed must not stop the service from starting.
            _logger.LogWarning(exception, "Organisation seed skipped: the hierarchy could not be read");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Creates whatever is missing under the existing root and returns how many nodes it added. Exposed
    /// statically so a test can seed a fixture database without a host.
    /// </summary>
    public static async Task<int> SeedAsync(
        OptimumCoreDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var root = await db.OrgUnits
            .FirstOrDefaultAsync(unit => unit.Level == OrgUnitLevel.Organization, cancellationToken);

        if (root is null)
        {
            return 0;
        }

        var byCode = await db.OrgUnits
            .ToDictionaryAsync(unit => unit.Code, unit => unit, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var countries = await db.Countries
            .Where(country => country.IsActive)
            .Select(country => country.Code)
            .ToArrayAsync(cancellationToken);

        var created = 0;

        foreach (var (code, name) in Departments)
        {
            if (!byCode.TryGetValue(code, out var department))
            {
                department = OrgUnit.CreateChild(code, name, root, now);

                db.OrgUnits.Add(department);
                byCode[code] = department;
                created++;
            }

            foreach (var (country, city, days, startHour, endHour, offset) in Offices)
            {
                var unitCode = $"{code}-{country}";

                if (byCode.ContainsKey(unitCode))
                {
                    continue;
                }

                if (!countries.Contains(country, StringComparer.OrdinalIgnoreCase))
                {
                    // Without the country row the calendar has no master entry to point at; skip, never throw.
                    continue;
                }

                var unit = OrgUnit.CreateChild(unitCode, $"{name} — {city}", department, now);

                unit.SetCalendar(
                    country,
                    city,
                    string.Join(',', days),
                    new TimeOnly(startHour, 0),
                    new TimeOnly(endHour, 0),
                    offset);

                db.OrgUnits.Add(unit);
                byCode[unitCode] = unit;
                created++;

                foreach (var (teamCode, teamName) in Teams)
                {
                    var teamFullCode = $"{teamCode}-{country}";

                    if (byCode.ContainsKey(teamFullCode))
                    {
                        continue;
                    }

                    var team = OrgUnit.CreateChild(teamFullCode, teamName, unit, now);

                    db.OrgUnits.Add(team);
                    byCode[teamFullCode] = team;
                    created++;
                }
            }
        }

        if (created > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return created;
    }
}
