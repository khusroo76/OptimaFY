using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// The register of what holds what. A reference-data row is never removed on a guess: the admin service asks this
/// class, and this class answers from rows written at the moment of use.
/// <para>
/// A row is written in the same unit of work as the thing that took the value, so the two cannot disagree. The
/// caller saves; this class only stages the change - which is why recording a usage and setting a price can be
/// one transaction.
/// </para>
/// </summary>
public sealed class ReferenceDataUsageLog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;

    public ReferenceDataUsageLog(OptimumCoreDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Records that a row holds a value now; recording the same pair twice refreshes the snapshot.</summary>
    public async Task RecordAsync(
        string setCode,
        string itemCode,
        string usedByType,
        Guid usedById,
        string usedByLabel,
        LookupSnapshot? snapshot = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Normalize(setCode);
        var code = ReferenceDataItem.NormalizeCode(itemCode);
        var type = (usedByType ?? string.Empty).Trim();
        var json = snapshot?.ToJson() ?? "{}";
        var now = _clock.UtcNow;

        var existing = await _db.ReferenceDataUsages.FirstOrDefaultAsync(
            usage => usage.SetCode == set && usage.ItemCode == code
                && usage.UsedByType == type && usage.UsedById == usedById,
            cancellationToken);

        if (existing is not null)
        {
            existing.Refresh(json, usedByLabel, now, actor);
            return;
        }

        _db.ReferenceDataUsages.Add(
            ReferenceDataUsage.Record(set, code, type, usedById, usedByLabel, json, now, actor));
    }

    /// <summary>Forgets that a row holds a value: a price that moved to another currency releases the old one.</summary>
    public async Task ReleaseAsync(
        string setCode,
        string itemCode,
        string usedByType,
        Guid usedById,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Normalize(setCode);
        var code = ReferenceDataItem.NormalizeCode(itemCode);
        var type = (usedByType ?? string.Empty).Trim();

        var holder = await _db.ReferenceDataUsages.FirstOrDefaultAsync(
            usage => usage.SetCode == set && usage.ItemCode == code
                && usage.UsedByType == type && usage.UsedById == usedById,
            cancellationToken);

        if (holder is not null)
        {
            _db.ReferenceDataUsages.Remove(holder);
        }
    }

    /// <summary>Who holds a value right now, newest first.</summary>
    public async Task<IReadOnlyList<ReferenceDataUsageResponse>> ListAsync(
        string setCode,
        string itemCode,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Normalize(setCode);
        var code = ReferenceDataItem.NormalizeCode(itemCode);

        var rows = await _db.ReferenceDataUsages.AsNoTracking()
            .Where(usage => usage.SetCode == set && usage.ItemCode == code)
            .OrderByDescending(usage => usage.RecordedAt)
            .ToArrayAsync(cancellationToken);

        return rows.Select(Project).ToArray();
    }

    /// <summary>The codes of a set that something holds, in one query - what the list screen marks a row with.</summary>
    public async Task<string[]> UsedCodesAsync(string setCode, CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Normalize(setCode);

        return await _db.ReferenceDataUsages.AsNoTracking()
            .Where(usage => usage.SetCode == set)
            .Select(usage => usage.ItemCode)
            .Distinct()
            .ToArrayAsync(cancellationToken);
    }

    private static ReferenceDataUsageResponse Project(ReferenceDataUsage usage) => new(
        usage.SetCode,
        usage.ItemCode,
        usage.UsedByType,
        usage.UsedById,
        usage.UsedByLabel,
        usage.SnapshotJson,
        usage.RecordedAt,
        usage.RecordedBy);
}
