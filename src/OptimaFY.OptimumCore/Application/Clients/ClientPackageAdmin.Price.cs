using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>One amount to set for one currency. The flag falls back to the package's own flag.</summary>
public sealed record SetClientPackagePriceRequest(decimal Amount, bool? IsPriceInclusiveWithTax = null);

/// <summary>
/// The per-currency price list of a client package (decision 13). Each currency carries its own amount:
/// nothing converts, nothing scales, and the only arithmetic anywhere is the quote that adds an optional
/// check's unit cost to the amount of the currency it is quoted in.
/// </summary>
public sealed partial class ClientPackageAdmin
{
    /// <summary>Sets - or re-prices - the amount of one currency on one package.</summary>
    public async Task<Result<ClientPackageDetailResponse>> SetPriceAsync(
        Guid clientId,
        Guid packageId,
        string currencyCode,
        SetClientPackagePriceRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return NotFound(clientId);
        }

        if (!client.IsActive)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before pricing a package.");
        }

        var package = await ActivePackageAsync(clientId, packageId, cancellationToken);

        if (package is null)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackageNotFound,
                $"Client {clientId} offers no active package {packageId}.");
        }

        var code = Currency.Normalize(currencyCode);

        var currency = await _db.Currencies.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        if (currency is null)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.CurrencyNotFound,
                $"Currency '{code}' is not in the currency master.");
        }

        if (!currency.IsActive)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.CurrencyInactive,
                $"Currency '{code}' is inactive and cannot be quoted.");
        }

        if (request.Amount < 0m)
        {
            return Result<ClientPackageDetailResponse>.Fail(AppError.Validation(
                nameof(request.Amount), "A price cannot be negative."));
        }

        var existing = await _db.ClientPackagePrices
            .FirstOrDefaultAsync(price => price.ClientPackageId == package.Id
                && price.CurrencyCode == code, cancellationToken);

        var now = _clock.UtcNow;
        var inclusive = request.IsPriceInclusiveWithTax ?? package.IsPriceInclusiveWithTax;

        if (existing is null)
        {
            existing = ClientPackagePrice.Set(
                package.Id, code, request.Amount, inclusive, now, _currentUser.SubjectName);

            _db.ClientPackagePrices.Add(existing);
        }
        else
        {
            existing.Change(request.Amount, inclusive, now);
        }

        Stamp(
            client,
            package,
            ClientAuditActions.PriceSet,
            $"Package '{package.PackageCode}' priced at {request.Amount} {code} for {client.ClientCode}.",
            existing.Id.ToString(),
            $"{package.PackageCode}:{code}",
            JsonSerializer.Serialize(new
            {
                currency = code,
                amount = existing.Amount,
                isPriceInclusiveWithTax = existing.IsPriceInclusiveWithTax,
            }),
            now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPackageDetailResponse>.Ok(await ProjectAsync(package, cancellationToken));
    }

    /// <summary>
    /// Removes one currency from a package's price list. The last currency cannot be removed: a package
    /// with no amount cannot be quoted, and publication would refuse it anyway.
    /// </summary>
    public async Task<Result<ClientPackageDetailResponse>> RemovePriceAsync(
        Guid clientId,
        Guid packageId,
        string currencyCode,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return NotFound(clientId);
        }

        var package = await ActivePackageAsync(clientId, packageId, cancellationToken);

        if (package is null)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackageNotFound,
                $"Client {clientId} offers no active package {packageId}.");
        }

        var code = Currency.Normalize(currencyCode);

        var prices = await _db.ClientPackagePrices
            .Where(price => price.ClientPackageId == package.Id)
            .ToArrayAsync(cancellationToken);

        var target = prices.FirstOrDefault(price =>
            string.Equals(price.CurrencyCode, code, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackageCurrencyNotPriced,
                $"Package '{package.PackageCode}' has no {code} price to remove.");
        }

        if (prices.Length == 1)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackagePriceMissing,
                $"Package '{package.PackageCode}' would be left with no price; set another currency first.");
        }

        _db.ClientPackagePrices.Remove(target);

        Stamp(
            client,
            package,
            ClientAuditActions.PriceRemoved,
            $"Package '{package.PackageCode}' is no longer quoted in {code} for {client.ClientCode}.",
            target.Id.ToString(),
            $"{package.PackageCode}:{code}",
            JsonSerializer.Serialize(new { currency = code, removed = true }),
            _clock.UtcNow);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPackageDetailResponse>.Ok(await ProjectAsync(package, cancellationToken));
    }

    /// <summary>A price move is a configuration move: it bumps the version and lands on the timeline.</summary>
    private void Stamp(
        Client client,
        ClientCheckPackage package,
        string action,
        string summary,
        string? entityId,
        string? entityLabel,
        string detailJson,
        DateTimeOffset now)
    {
        var version = client.BumpConfiguration(now);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            client.Id,
            ConfigurationTypes.Price,
            package.Id,
            entityLabel ?? package.PackageCode,
            fromVersion: 0,
            toVersion: 0,
            ConfigurationChangeType.Repriced,
            detailJson,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            client.Id,
            action,
            ClientAuditEntityTypes.Price,
            summary,
            version,
            entityId: entityId,
            entityLabel: entityLabel,
            detailJson: detailJson);
    }
}
