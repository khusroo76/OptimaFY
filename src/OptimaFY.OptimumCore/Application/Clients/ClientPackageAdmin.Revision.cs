using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>Replacing a package instead of editing it: the previous version and its prices stay on disk.</summary>
public sealed partial class ClientPackageAdmin
{
    /// <summary>
    /// Revises an authored package. The current row is retired and a fresh one is written at the next
    /// client version - a case that quoted the old package can still be explained - and its prices are
    /// carried over so a revision never silently un-prices a currency.
    /// </summary>
    public async Task<Result<ClientPackageDetailResponse>> ReviseAsync(
        Guid clientId,
        Guid packageId,
        ReviseClientPackageRequest request,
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
                $"Client '{client.ClientCode}' is deactivated; reactivate it before revising a package.");
        }

        var current = await ActivePackageAsync(clientId, packageId, cancellationToken);

        if (current is null)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackageNotFound,
                $"Client {clientId} offers no active package {packageId}.");
        }

        var schema = CheckPackageSchema.Parse(current.DefinitionJson);

        var nameEn = string.IsNullOrWhiteSpace(request.PackageNameEn)
            ? current.PackageNameEn
            : request.PackageNameEn.Trim();

        string[] members;

        if (request.CheckCodes is null)
        {
            members = schema?.AllCheckCodes.ToArray() ?? [];
        }
        else
        {
            var resolved = await ResolveMembersAsync(clientId, request.CheckCodes, cancellationToken);

            if (resolved.IsFailure)
            {
                return Result<ClientPackageDetailResponse>.Fail(resolved.Error!);
            }

            members = resolved.Value;
        }

        if (members.Length == 0)
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackageInvalid,
                "A package must name at least one check the client has adopted.");
        }

        var now = _clock.UtcNow;

        var revisedSchema = new CheckPackageSchema(
            current.PackageCode,
            nameEn,
            Blank(request.PackageNameAr) ?? current.PackageNameAr,
            current.Price,
            current.Currency,
            members.Select(member => new CheckPackageMemberSchema(member)).ToArray());

        var revised = ClientCheckPackage.Adopt(
            clientId,
            current.SourcePackageDefinitionId,
            current.SourceVersion,
            current.PackageCode,
            nameEn,
            revisedSchema.ToCanonicalJson(),
            current.Price,
            current.Currency,
            _currentUser.SubjectName,
            now,
            request.PackageNameAr ?? current.PackageNameAr,
            current.Origin,
            current.Version + 1,
            request.IsPriceInclusiveWithTax ?? current.IsPriceInclusiveWithTax,
            request.DescriptionEn ?? current.DescriptionEn,
            request.DescriptionAr ?? current.DescriptionAr);

        current.Retire(now);

        _db.ClientCheckPackages.Add(revised);

        var prices = await _db.ClientPackagePrices
            .Where(price => price.ClientPackageId == current.Id)
            .ToArrayAsync(cancellationToken);

        foreach (var price in prices)
        {
            _db.ClientPackagePrices.Add(ClientPackagePrice.Set(
                revised.Id,
                price.CurrencyCode,
                price.Amount,
                price.IsPriceInclusiveWithTax,
                now,
                _currentUser.SubjectName));
        }

        Record(
            client,
            revised,
            ConfigurationChangeType.Migrated,
            current.Version,
            revised.Version,
            ClientAuditActions.PackageUpdated,
            $"{client.ClientCode} revised package '{revised.PackageCode}' " +
            $"v{current.Version} -> v{revised.Version} ({members.Length} checks, {prices.Length} currencies).",
            revisedSchema.ToCanonicalJson(),
            now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPackageDetailResponse>.Ok(await ProjectAsync(revised, cancellationToken));
    }

    /// <summary>
    /// Retires a package the client no longer sells. The row is kept - with its prices - because the
    /// cases that ran under it have to stay explainable; only the offer is switched off.
    /// </summary>
    public async Task<Result> RetireAsync(
        Guid clientId,
        Guid packageId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result.Fail(ErrorCodes.ClientNotFound, $"Client {clientId} does not exist.");
        }

        var current = await ActivePackageAsync(clientId, packageId, cancellationToken);

        if (current is null)
        {
            return Result.Fail(ErrorCodes.ClientPackageNotFound,
                $"Client {clientId} offers no active package {packageId}.");
        }

        var now = _clock.UtcNow;

        current.Retire(now);

        Record(
            client,
            current,
            ConfigurationChangeType.Retired,
            current.Version,
            toVersion: 0,
            ClientAuditActions.PackageRetired,
            $"{client.ClientCode} retired package '{current.PackageCode}' v{current.Version}.",
            current.DefinitionJson,
            now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }
}
