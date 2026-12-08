using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>The currency master: ISO 4217 codes and the precision money in them is rendered at.</summary>
public sealed partial class LookupAdmin
{
    public async Task<Result<IReadOnlyList<CurrencyResponse>>> ListCurrenciesAsync(
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        var currencies = _db.Currencies.AsNoTracking();

        if (!includeInactive)
        {
            currencies = currencies.Where(currency => currency.IsActive);
        }

        var rows = await currencies.OrderBy(currency => currency.Code).ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<CurrencyResponse>>.Ok(rows.Select(Project).ToArray());
    }

    /// <summary>
    /// Adds a currency. <c>DecimalPlaces</c> is what every amount in it is rendered at - 3 for the Gulf
    /// dinars, 0 for the yen - so it is validated here rather than trusted from the caller.
    /// </summary>
    public async Task<Result<CurrencyResponse>> CreateCurrencyAsync(
        CreateCurrencyRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!Currency.IsValidCode(request.Code))
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyNotFound,
                "A currency code is three letters (ISO 4217).");
        }

        var decimalPlaces = request.DecimalPlaces ?? 2;

        if (!Currency.IsValidPrecision(decimalPlaces))
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyPrecisionInvalid,
                $"A currency allows {Currency.MinDecimalPlaces}-{Currency.MaxDecimalPlaces} decimal places.");
        }

        var code = Currency.Normalize(request.Code);

        if (await _db.Currencies.AnyAsync(currency => currency.Code == code, cancellationToken))
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyCodeExists,
                $"Currency '{code}' already exists.");
        }

        Currency created;

        try
        {
            created = Currency.Create(code, request.NameEn ?? string.Empty, _clock.UtcNow,
                (byte)decimalPlaces, request.NameAr, request.Symbol);
        }
        catch (ArgumentException exception)
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyPrecisionInvalid, exception.Message);
        }

        _db.Currencies.Add(created);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CurrencyResponse>.Ok(Project(created));
    }

    public async Task<Result<CurrencyResponse>> UpdateCurrencyAsync(
        string currencyCode,
        UpdateCurrencyRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = Currency.Normalize(currencyCode);

        var currency = await _db.Currencies
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        if (currency is null)
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyNotFound,
                $"Currency '{code}' does not exist.");
        }

        var decimalPlaces = request.DecimalPlaces ?? currency.DecimalPlaces;

        if (!Currency.IsValidPrecision(decimalPlaces))
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyPrecisionInvalid,
                $"A currency allows {Currency.MinDecimalPlaces}-{Currency.MaxDecimalPlaces} decimal places.");
        }

        try
        {
            currency.Describe(
                string.IsNullOrWhiteSpace(request.NameEn) ? currency.NameEn : request.NameEn,
                (byte)decimalPlaces,
                _clock.UtcNow,
                request.NameAr ?? currency.NameAr,
                request.Symbol ?? currency.Symbol);
        }
        catch (ArgumentException exception)
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyPrecisionInvalid, exception.Message);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CurrencyResponse>.Ok(Project(currency));
    }

    public async Task<Result<CurrencyResponse>> SetCurrencyActiveAsync(
        string currencyCode,
        bool active,
        CancellationToken cancellationToken = default)
    {
        var code = Currency.Normalize(currencyCode);

        var currency = await _db.Currencies
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        if (currency is null)
        {
            return Result<CurrencyResponse>.Fail(ErrorCodes.CurrencyNotFound,
                $"Currency '{code}' does not exist.");
        }

        currency.SetActive(active, _clock.UtcNow);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CurrencyResponse>.Ok(Project(currency));
    }

    private static CurrencyResponse Project(Currency currency) => new(
        currency.Code,
        currency.NameEn,
        currency.NameAr,
        currency.Symbol,
        currency.DecimalPlaces,
        currency.IsActive,
        currency.CreatedAt,
        currency.UpdatedAt);
}
