using Microsoft.EntityFrameworkCore;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The helpers every package write shares: the audit stamp and the read projection.</summary>
public sealed partial class ClientPackageAdmin
{
    /// <summary>The client's active package by id, tracked for writing, or null when it has none.</summary>
    private Task<ClientCheckPackage?> ActivePackageAsync(
        Guid clientId,
        Guid packageId,
        CancellationToken cancellationToken) =>
        _db.ClientCheckPackages.FirstOrDefaultAsync(row => row.Id == packageId
            && row.ClientId == clientId
            && row.Status == ConfigurationStatus.Active, cancellationToken);

    /// <summary>
    /// Stamps one write: the client's configuration version moves, the change lands on the client's
    /// timeline, and the line that explains it lands in the client's own audit log.
    /// </summary>
    private void Record(
        Client client,
        ClientCheckPackage package,
        ConfigurationChangeType changeType,
        int fromVersion,
        int toVersion,
        string action,
        string summary,
        string snapshotJson,
        DateTimeOffset now)
    {
        var version = client.BumpConfiguration(now);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            client.Id,
            ConfigurationTypes.Package,
            package.Id,
            package.PackageCode,
            fromVersion,
            toVersion,
            changeType,
            snapshotJson,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            client.Id,
            action,
            ClientAuditEntityTypes.Package,
            summary,
            version,
            entityId: package.Id.ToString(),
            entityLabel: package.PackageCode,
            detailJson: snapshotJson);
    }

    private async Task<ClientPackageDetailResponse> ProjectAsync(
        ClientCheckPackage package,
        CancellationToken cancellationToken)
    {
        var prices = await _db.ClientPackagePrices.AsNoTracking()
            .Where(price => price.ClientPackageId == package.Id)
            .OrderBy(price => price.CurrencyCode)
            .ToArrayAsync(cancellationToken);

        var codes = prices.Select(price => price.CurrencyCode).ToArray();

        var precisions = await _db.Currencies.AsNoTracking()
            .Where(currency => codes.Contains(currency.Code))
            .ToDictionaryAsync(currency => currency.Code, currency => currency.DecimalPlaces, cancellationToken);

        var schema = CheckPackageSchema.Parse(package.DefinitionJson);

        return new ClientPackageDetailResponse(
            package.Id,
            package.PackageCode,
            package.PackageNameEn,
            package.PackageNameAr,
            package.Version,
            package.Origin.ToString(),
            package.Status.ToString(),
            package.Price,
            package.Currency,
            package.IsPriceInclusiveWithTax,
            schema?.AllCheckCodes ?? [],
            prices.Select(price => new ClientPackagePriceResponse(
                price.CurrencyCode,
                price.Amount,
                price.IsPriceInclusiveWithTax,
                precisions.GetValueOrDefault(price.CurrencyCode, (byte)2),
                price.UpdatedAt ?? price.CreatedAt)).ToArray(),
            package.CreatedAt,
            package.UpdatedAt);
    }
}
