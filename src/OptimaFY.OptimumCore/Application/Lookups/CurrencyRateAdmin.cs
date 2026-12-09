using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// The currency-rate history. A rate is a row with an effective date, never a column that is overwritten: the
/// question a report asks is what the rate <em>was</em> on the day of the transaction, and a single mutable
/// value cannot answer it.
/// <para>
/// Resolution is "latest row effective on or before the date in question". Nothing converts an amount by itself:
/// a converted price is a commercial decision, so the platform records the rate a price was quoted against and
/// leaves the arithmetic to the report that needs it.
/// </para>
/// </summary>
public sealed class CurrencyRateAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;

    public CurrencyRateAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        ICurrentUser currentUser)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
    }

    /// <summary>The rate history, newest first, optionally narrowed to one currency and one base.</summary>
    public async Task<Result<IReadOnlyList<CurrencyRateResponse>>> ListAsync(
        string? currencyCode,
        string? baseCurrencyCode,
        CancellationToken cancellationToken = default)
    {
        var query = _db.CurrencyRates.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(currencyCode))
        {
            var code = Currency.Normalize(currencyCode);
            query = query.Where(rate => rate.CurrencyCode == code);
        }

        if (!string.IsNullOrWhiteSpace(baseCurrencyCode))
        {
            var baseCode = Currency.Normalize(baseCurrencyCode);
            query = query.Where(rate => rate.BaseCurrencyCode == baseCode);
        }

        var rows = await query
            .OrderByDescending(rate => rate.EffectiveFrom)
            .ThenByDescending(rate => rate.RecordedAt)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<CurrencyRateResponse>>.Ok(rows.Select(Project).ToArray());
    }

    /// <summary>
    /// Records a rate. The same currency, base and day twice is a conflict rather than an edit: history is
    /// append-only, so a correction is a second row recorded later on the same day.
    /// </summary>
    public async Task<Result<CurrencyRateResponse>> RecordAsync(
        string currencyCode,
        RecordCurrencyRateRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = Currency.Normalize(currencyCode);
        var baseCode = Currency.Normalize(request.BaseCurrencyCode);

        if (request.Rate is null)
        {
            return Result<CurrencyRateResponse>.Fail(ErrorCodes.ValidationFailed, "A rate is required.");
        }

        if (await _db.Currencies.AsNoTracking().AllAsync(row => row.Code != code, cancellationToken))
        {
            return Result<CurrencyRateResponse>.Fail(ErrorCodes.CurrencyNotFound,
                $"Currency {code} is not in the currency master.");
        }

        if (await _db.Currencies.AsNoTracking().AllAsync(row => row.Code != baseCode, cancellationToken))
        {
            return Result<CurrencyRateResponse>.Fail(ErrorCodes.CurrencyNotFound,
                $"Base currency {baseCode} is not in the currency master.");
        }

        var effectiveFrom = request.EffectiveFrom ?? _clock.UtcNow;

        if (await _db.CurrencyRates.AnyAsync(
                rate => rate.CurrencyCode == code && rate.BaseCurrencyCode == baseCode
                    && rate.EffectiveFrom == effectiveFrom,
                cancellationToken))
        {
            return Result<CurrencyRateResponse>.Fail(ErrorCodes.CurrencyRateExists,
                $"A {code}/{baseCode} rate is already on record from {effectiveFrom:yyyy-MM-dd HH:mm}.");
        }

        CurrencyRate recorded;

        try
        {
            recorded = CurrencyRate.Record(
                code, baseCode, request.Rate.Value, effectiveFrom, _clock.UtcNow, _currentUser.SubjectName);
        }
        catch (ArgumentException exception)
        {
            return Result<CurrencyRateResponse>.Fail(ErrorCodes.ValidationFailed, exception.Message);
        }

        _db.CurrencyRates.Add(recorded);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CurrencyRateResponse>.Ok(Project(recorded));
    }

    /// <summary>What the rate was on a date: the newest row effective on or before it, never the newest row.</summary>
    public async Task<Result<CurrencyRateResponse>> FindAsOfAsync(
        string currencyCode,
        string? baseCurrencyCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default)
    {
        var code = Currency.Normalize(currencyCode);
        var baseCode = Currency.Normalize(baseCurrencyCode);

        var rate = await _db.CurrencyRates.AsNoTracking()
            .Where(row => row.CurrencyCode == code && row.BaseCurrencyCode == baseCode
                && row.EffectiveFrom <= asOf)
            .OrderByDescending(row => row.EffectiveFrom)
            .ThenByDescending(row => row.RecordedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return rate is null
            ? Result<CurrencyRateResponse>.Fail(ErrorCodes.CurrencyRateMissing,
                $"No {baseCode} rate is on record for {code} as of {asOf:yyyy-MM-dd}.")
            : Result<CurrencyRateResponse>.Ok(Project(rate));
    }

    /// <summary>
    /// Freezes a currency and the rate in force on a date, for the row that is about to quote it. A missing rate is
    /// not a failure here: the price is still a price, it simply carries no conversion figure.
    /// </summary>
    public async Task<CurrencySnapshot> SnapshotAsync(
        string currencyCode,
        string? baseCurrencyCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default)
    {
        var code = Currency.Normalize(currencyCode);

        var currency = await _db.Currencies.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        var baseCode = string.IsNullOrWhiteSpace(baseCurrencyCode)
            ? null
            : Currency.Normalize(baseCurrencyCode);

        CurrencyRateResponse? rate = null;

        if (baseCode is not null)
        {
            var found = await FindAsOfAsync(code, baseCode, asOf, cancellationToken);

            if (found.IsSuccess)
            {
                rate = found.Value;
            }
        }

        return new CurrencySnapshot(
            code,
            currency?.NameEn ?? code,
            currency?.NameAr,
            currency?.DecimalPlaces ?? 2,
            baseCode,
            rate?.Rate,
            rate?.EffectiveFrom,
            _clock.UtcNow);
    }

    private static CurrencyRateResponse Project(CurrencyRate rate) => new(
        rate.CurrencyCode,
        rate.BaseCurrencyCode,
        rate.Rate,
        rate.EffectiveFrom,
        rate.RecordedAt,
        rate.RecordedBy);
}
