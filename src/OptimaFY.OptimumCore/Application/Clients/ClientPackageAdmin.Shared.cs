using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The helpers every package write shares: member resolution and price validation.</summary>
public sealed partial class ClientPackageAdmin
{
    /// <summary>
    /// Proves the package's members are checks this client actually runs. A package may only name an
    /// adopted, active check - the validator has no way to run anything else.
    /// </summary>
    private async Task<Result<string[]>> ResolveMembersAsync(
        Guid clientId,
        IReadOnlyList<string>? checkCodes,
        CancellationToken cancellationToken)
    {
        var requested = (checkCodes ?? [])
            .Select(CoreCheckDefinition.Normalize)
            .Where(code => code.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (requested.Length == 0)
        {
            return Result<string[]>.Fail(ErrorCodes.ClientPackageInvalid,
                "A package must name at least one check the client has adopted.");
        }

        var adopted = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .Select(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);

        var unknown = requested
            .Where(code => !adopted.Contains(code, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        return unknown.Length > 0
            ? Result<string[]>.Fail(ErrorCodes.ClientCheckNotFound,
                $"The package names check(s) the client has not adopted: {string.Join(", ", unknown)}.")
            : Result<string[]>.Ok(requested);
    }

    /// <summary>
    /// Conforms and validates the amounts. Each one must be a non-negative amount in an active currency,
    /// and a currency may appear once per package - two amounts for SAR is a typo, not an offer.
    /// </summary>
    private async Task<Result<ClientPackagePriceRequest[]>> NormalisePricesAsync(
        IReadOnlyList<ClientPackagePriceRequest>? prices,
        CancellationToken cancellationToken)
    {
        if (prices is null || prices.Count == 0)
        {
            return Result<ClientPackagePriceRequest[]>.Fail(ErrorCodes.ClientPackagePriceMissing,
                "A package needs at least one price, in one currency.");
        }

        var conformed = prices
            .Select(price => price with { CurrencyCode = Currency.Normalize(price.CurrencyCode) })
            .ToArray();

        var duplicate = conformed
            .GroupBy(price => price.CurrencyCode ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicate is not null)
        {
            return Result<ClientPackagePriceRequest[]>.Fail(AppError.Validation(
                nameof(prices), $"Currency '{duplicate.Key}' is priced twice on the same package."));
        }

        var negative = conformed.FirstOrDefault(price => price.Amount < 0m);

        if (negative is not null)
        {
            return Result<ClientPackagePriceRequest[]>.Fail(AppError.Validation(
                nameof(prices), $"Currency '{negative.CurrencyCode}' carries a negative amount."));
        }

        var codes = conformed.Select(price => price.CurrencyCode ?? string.Empty).ToArray();

        var known = await _db.Currencies.AsNoTracking()
            .Where(currency => codes.Contains(currency.Code))
            .Select(currency => new { currency.Code, currency.IsActive })
            .ToArrayAsync(cancellationToken);

        foreach (var price in conformed)
        {
            var currency = known.FirstOrDefault(row =>
                string.Equals(row.Code, price.CurrencyCode, StringComparison.OrdinalIgnoreCase));

            if (currency is null)
            {
                return Result<ClientPackagePriceRequest[]>.Fail(ErrorCodes.CurrencyNotFound,
                    $"Currency '{price.CurrencyCode}' is not in the currency master.");
            }

            if (!currency.IsActive)
            {
                return Result<ClientPackagePriceRequest[]>.Fail(ErrorCodes.CurrencyInactive,
                    $"Currency '{price.CurrencyCode}' is inactive and cannot be quoted.");
            }
        }

        return Result<ClientPackagePriceRequest[]>.Ok(conformed);
    }
}
