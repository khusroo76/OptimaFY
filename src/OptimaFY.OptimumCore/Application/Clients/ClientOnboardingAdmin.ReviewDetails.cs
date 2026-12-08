using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The review half of the onboarding service: what would be published, and who decided what.</summary>
public sealed partial class ClientOnboardingAdmin
{
    /// <summary>
    /// The reviewer's single answer: the record, the configuration that would be released, every blocker,
    /// and the decisions taken so far. It reads the same methods the publish call uses, so the screen can
    /// never promise a release that the publish call then refuses.
    /// </summary>
    public async Task<Result<ClientReviewDetailsResponse>> ReviewDetailsAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientReviewDetailsResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var caseflow = await _db.ClientCaseflows.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientId == clientId
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        var checks = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);

        var packages = await _db.ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.PackageCode)
            .ToArrayAsync(cancellationToken);

        var packageIds = packages.Select(package => package.Id).ToArray();

        var prices = packageIds.Length == 0
            ? []
            : await _db.ClientPackagePrices.AsNoTracking()
                .Where(price => packageIds.Contains(price.ClientPackageId))
                .ToArrayAsync(cancellationToken);

        var currencies = await _db.Currencies.AsNoTracking()
            .ToDictionaryAsync(currency => currency.Code, currency => currency.DecimalPlaces, cancellationToken);

        var fields = await _db.ClientPersonalDataFields.AsNoTracking()
            .Where(field => field.ClientId == clientId && field.Status == ConfigurationStatus.Active)
            .OrderBy(field => field.DisplayOrder)
            .ThenBy(field => field.FieldCode)
            .ToArrayAsync(cancellationToken);

        var countryName = client.CountryCode is null
            ? null
            : await _db.Countries.AsNoTracking()
                .Where(country => country.Code == client.CountryCode)
                .Select(country => country.NameEn)
                .FirstOrDefaultAsync(cancellationToken);

        var approvals = await _db.ClientApprovals.AsNoTracking()
            .Where(approval => approval.ClientId == clientId)
            .OrderByDescending(approval => approval.OccurredAt)
            .ThenByDescending(approval => (int)approval.Action)
            .ToArrayAsync(cancellationToken);

        return Result<ClientReviewDetailsResponse>.Ok(new ClientReviewDetailsResponse(
            Project(client),
            client.CountryCode,
            countryName,
            caseflow?.SourceDefinitionId,
            caseflow?.SourceVersion,
            checks.Select(check => new ReviewCheckItem(
                check.CheckCode,
                check.CheckNameEn,
                check.Family,
                check.Version,
                check.Origin.ToString())).ToArray(),
            packages.Select(package => new ReviewPackageItem(
                package.Id,
                package.PackageCode,
                package.PackageNameEn,
                package.Version,
                package.Origin.ToString(),
                prices
                    .Where(price => price.ClientPackageId == package.Id)
                    .OrderBy(price => price.CurrencyCode)
                    .Select(price => new ReviewPriceItem(
                        price.CurrencyCode,
                        price.Amount,
                        price.IsPriceInclusiveWithTax,
                        currencies.GetValueOrDefault(price.CurrencyCode, (byte)2)))
                    .ToArray())).ToArray(),
            fields.Select(field => new ReviewPersonalDataItem(
                field.FieldCode,
                field.LabelEn,
                field.FieldType.ToString(),
                field.Version,
                field.IsRequired)).ToArray(),
            await BlockersAsync(client, cancellationToken),
            approvals.Select(Project).ToArray()));
    }
}
