using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// Where a check body's <c>optionsFrom</c> reads its options: the reference data the administrator
/// maintains. A dropdown of document types is therefore a picker over one set, not a list retyped into every
/// body - rename a type once and the next published version of every check agrees.
/// <para>
/// Only the active rows are offered, in display order, and the option value is the stable code rather than the
/// label: a submission that stored "Passport" would break the day someone renames it, while <c>PASSPORT</c>
/// survives the rename. The two typed masters answer from their own tables; the flat sets from the item table.
/// </para>
/// <para>
/// A set the platform does not own answers null, which is what makes publishing fail rather than produce a
/// silently empty picker.
/// </para>
/// </summary>
public sealed class ReferenceDataSource : ICheckOptionSource
{
    private readonly OptimumCoreDbContext _db;

    public ReferenceDataSource(OptimumCoreDbContext db) => _db = db;

    public async Task<IReadOnlyList<CheckOptionSchema>?> FindOptionsAsync(
        string setCode,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return null;
        }

        if (set.Code == ReferenceDataSets.Countries)
        {
            var countries = await _db.Countries.AsNoTracking()
                .Where(country => country.IsActive)
                .OrderBy(country => country.NameEn)
                .Select(country => new { country.Code, country.NameEn, country.NameAr })
                .ToArrayAsync(cancellationToken);

            return countries
                .Select(country => new CheckOptionSchema(country.Code, country.NameEn, country.NameAr))
                .ToArray();
        }

        if (set.Code == ReferenceDataSets.Currencies)
        {
            var currencies = await _db.Currencies.AsNoTracking()
                .Where(currency => currency.IsActive)
                .OrderBy(currency => currency.Code)
                .Select(currency => new { currency.Code, currency.NameEn, currency.NameAr })
                .ToArrayAsync(cancellationToken);

            return currencies
                .Select(currency => new CheckOptionSchema(currency.Code, currency.NameEn, currency.NameAr))
                .ToArray();
        }

        var items = await _db.ReferenceDataItems.AsNoTracking()
            .Where(item => item.SetCode == set.Code && item.IsActive)
            .OrderBy(item => item.DisplayOrder)
            .ThenBy(item => item.LabelEn)
            .Select(item => new { item.Code, item.LabelEn, item.LabelAr })
            .ToArrayAsync(cancellationToken);

        return items
            .Select(item => new CheckOptionSchema(item.Code, item.LabelEn, item.LabelAr))
            .ToArray();
    }
}
