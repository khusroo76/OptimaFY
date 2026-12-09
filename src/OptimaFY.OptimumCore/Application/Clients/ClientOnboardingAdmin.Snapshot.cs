using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The validation half of the onboarding service: what blocks a release, and what it contains.</summary>
public sealed partial class ClientOnboardingAdmin
{
    /// <summary>
    /// What still stands between this record and a release. Every rule is read from the live tables, so a
    /// retired check or an unpriced package shows up here the moment it happens.
    /// </summary>
    private async Task<List<string>> BlockersAsync(Client client, CancellationToken cancellationToken)
    {
        var blockers = new List<string>(6);

        if (!client.IsActive)
        {
            blockers.Add(ClientPublishBlockers.Inactive);
        }

        if (client.CountryCode is null
            || !await _db.Countries.AnyAsync(
                country => country.Code == client.CountryCode && country.IsActive, cancellationToken))
        {
            blockers.Add(ClientPublishBlockers.Country);
        }

        if (!await _db.ClientCaseflows.AnyAsync(
            row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active, cancellationToken))
        {
            blockers.Add(ClientPublishBlockers.Caseflow);
        }

        if (!await _db.ClientCheckDefinitions.AnyAsync(
            row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active, cancellationToken))
        {
            blockers.Add(ClientPublishBlockers.Checks);
        }

        var packageIds = await _db.ClientCheckPackages
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        if (packageIds.Length == 0)
        {
            blockers.Add(ClientPublishBlockers.Packages);
        }
        else if (!await _db.ClientPackagePrices.AnyAsync(
            price => packageIds.Contains(price.ClientPackageId), cancellationToken))
        {
            blockers.Add(ClientPublishBlockers.PackagePrice);
        }

        // Decision 12: the personal-data fields pinned to a case are part of the offer, so a client with
        // none cannot be published - a case would have nothing to capture about the applicant.
        if (!await _db.ClientPersonalDataFields.AnyAsync(
            field => field.ClientId == client.Id && field.Status == ConfigurationStatus.Active,
            cancellationToken))
        {
            blockers.Add(ClientPublishBlockers.PersonalData);
        }

        return blockers;
    }

    /// <summary>
    /// The exact record that goes live, serialised. It is built from the live tables only - never from a
    /// previous publication - so re-publishing after a change cannot silently reuse stale bytes.
    /// </summary>
    private async Task<(string Json, string Fingerprint)> BuildSnapshotAsync(
        Client client,
        CancellationToken cancellationToken)
    {
        var caseflow = await _db.ClientCaseflows.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientId == client.Id
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        var checks = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);

        var packages = await _db.ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.PackageCode)
            .ToArrayAsync(cancellationToken);

        var packageIds = packages.Select(package => package.Id).ToArray();

        var prices = packageIds.Length == 0
            ? []
            : await _db.ClientPackagePrices.AsNoTracking()
                .Where(price => packageIds.Contains(price.ClientPackageId))
                .OrderBy(price => price.CurrencyCode)
                .ToArrayAsync(cancellationToken);

        var fields = await _db.ClientPersonalDataFields.AsNoTracking()
            .Where(field => field.ClientId == client.Id && field.Status == ConfigurationStatus.Active)
            .OrderBy(field => field.DisplayOrder)
            .ThenBy(field => field.FieldCode)
            .ToArrayAsync(cancellationToken);

        // The TAT agreement is part of what was approved: the release records the exact document (and its
        // fingerprint) that the clocks will read, so "which turn-around time did this client go live under?"
        // is answered by the publication and not by a later read of a mutable row.
        var tat = await _db.ClientTatAgreements.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientId == client.Id, cancellationToken);

        var snapshot = JsonSerializer.Serialize(new
        {
            clientCode = client.ClientCode,
            countryCode = client.CountryCode,
            configurationVersion = client.ConfigurationVersion,
            tat = tat is null
                ? null
                : new
                {
                    fingerprint = tat.Fingerprint,
                    configurationVersion = tat.ConfigurationVersion,
                    agreement = JsonSerializer.Deserialize<JsonElement>(tat.AgreementJson),
                },
            caseflow = caseflow is null
                ? null
                : new
                {
                    definitionId = caseflow.SourceDefinitionId,
                    version = caseflow.SourceVersion,
                    fingerprint = WorkflowDefinitionRules.Fingerprint(caseflow.WorkflowJson),
                },
            checks = checks.Select(check => new
            {
                checkCode = check.CheckCode,
                version = check.Version,
                origin = check.Origin.ToString(),
                family = check.Family,
                fingerprint = WorkflowDefinitionRules.Fingerprint(check.DefinitionJson),
            }),
            packages = packages.Select(package => new
            {
                packageCode = package.PackageCode,
                version = package.Version,
                origin = package.Origin.ToString(),
                isPriceInclusiveWithTax = package.IsPriceInclusiveWithTax,
                checks = CheckPackageSchema.Parse(package.DefinitionJson)?.AllCheckCodes ?? [],
                prices = prices
                    .Where(price => price.ClientPackageId == package.Id)
                    .Select(price => new
                    {
                        currency = price.CurrencyCode,
                        amount = price.Amount,
                        isPriceInclusiveWithTax = price.IsPriceInclusiveWithTax,
                    }),
            }),
            personalDataFields = fields.Select(field => new
            {
                fieldCode = field.FieldCode,
                version = field.Version,
                fieldType = field.FieldType.ToString(),
                isRequired = field.IsRequired,
            }),
        }, SnapshotOptions);

        return (snapshot, Fingerprint(snapshot));
    }
}
