using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;


/// <summary>
/// The write path for the packages a client offers (decisions 4 and 13). Two rules shape it.
/// <para>
/// First, a package is a client-side record: its members must be checks the client has already adopted,
/// so a package can never promise a check the validator would refuse. Second, a price is stored per
/// currency as its own amount - re-pricing a currency updates that row and adding a currency adds one,
/// and nothing anywhere converts between them.
/// </para>
/// <para>
/// Every write bumps the client's configuration version, which is what drops a published record back to
/// draft: a package that changed after the review is a package nobody approved.
/// </para>
/// </summary>
public sealed partial class ClientPackageAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly ClientAuditLog _audit;

    public ClientPackageAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        ICurrentUser currentUser,
        ClientAuditLog audit)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    public async Task<Result<IReadOnlyList<ClientPackageDetailResponse>>> ListAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Clients.AnyAsync(client => client.Id == clientId, cancellationToken))
        {
            return Result<IReadOnlyList<ClientPackageDetailResponse>>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var packages = await _db.ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.PackageCode)
            .ToArrayAsync(cancellationToken);

        var rows = new List<ClientPackageDetailResponse>(packages.Length);

        foreach (var package in packages)
        {
            rows.Add(await ProjectAsync(package, cancellationToken));
        }

        return Result<IReadOnlyList<ClientPackageDetailResponse>>.Ok(rows);
    }

    /// <summary>
    /// Authors a package for the client: its members are the client's own active checks, and it is created
    /// with its prices, because a package with no amount cannot be quoted and would block publication.
    /// </summary>
    public async Task<Result<ClientPackageDetailResponse>> AuthorAsync(
        Guid clientId,
        AuthorClientPackageRequest request,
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
                $"Client '{client.ClientCode}' is deactivated; reactivate it before offering a package.");
        }

        var code = CoreCheckPackage.Normalize(request.PackageCode);

        if (!CoreCheckPackage.IsValidCode(code))
        {
            return Result<ClientPackageDetailResponse>.Fail(AppError.Validation(
                nameof(request.PackageCode),
                $"A package code is 1-{CoreCheckPackage.MaxPackageCodeLength} letters, digits, dashes, " +
                "dots or underscores."));
        }

        if (string.IsNullOrWhiteSpace(request.PackageNameEn))
        {
            return Result<ClientPackageDetailResponse>.Fail(AppError.Validation(
                nameof(request.PackageNameEn), "A package name is required."));
        }

        if (await _db.ClientCheckPackages.AnyAsync(row => row.ClientId == clientId
            && row.PackageCode == code
            && row.Status == ConfigurationStatus.Active, cancellationToken))
        {
            return Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientPackageCodeExists,
                $"Client '{client.ClientCode}' already offers a package '{code}'.");
        }

        var members = await ResolveMembersAsync(clientId, request.CheckCodes, cancellationToken);

        if (members.IsFailure)
        {
            return Result<ClientPackageDetailResponse>.Fail(members.Error!);
        }

        var prices = await NormalisePricesAsync(request.Prices, cancellationToken);

        if (prices.IsFailure)
        {
            return Result<ClientPackageDetailResponse>.Fail(prices.Error!);
        }

        var now = _clock.UtcNow;
        var headline = prices.Value[0];
        var nameEn = request.PackageNameEn.Trim();

        var schema = new CheckPackageSchema(
            code,
            nameEn,
            Blank(request.PackageNameAr),
            headline.Amount,
            headline.CurrencyCode ?? string.Empty,
            members.Value.Select(member => new CheckPackageMemberSchema(member)).ToArray());

        var package = ClientCheckPackage.Adopt(
            clientId,
            Guid.Empty,
            sourceVersion: 0,
            code,
            nameEn,
            schema.ToCanonicalJson(),
            headline.Amount,
            headline.CurrencyCode ?? string.Empty,
            _currentUser.SubjectName,
            now,
            request.PackageNameAr,
            ClientPackageOrigin.Authored,
            version: 1,
            request.IsPriceInclusiveWithTax,
            request.DescriptionEn,
            request.DescriptionAr);

        _db.ClientCheckPackages.Add(package);

        foreach (var price in prices.Value)
        {
            _db.ClientPackagePrices.Add(ClientPackagePrice.Set(
                package.Id,
                price.CurrencyCode ?? string.Empty,
                price.Amount,
                price.IsPriceInclusiveWithTax ?? request.IsPriceInclusiveWithTax,
                now,
                _currentUser.SubjectName));
        }

        Record(
            client,
            package,
            ConfigurationChangeType.Adopted,
            fromVersion: 0,
            package.Version,
            ClientAuditActions.PackageAuthored,
            $"{client.ClientCode} authored package '{code}' v1 with {members.Value.Length} checks in " +
            $"{prices.Value.Length} currenc{(prices.Value.Length == 1 ? "y" : "ies")}.",
            schema.ToCanonicalJson(),
            now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPackageDetailResponse>.Ok(await ProjectAsync(package, cancellationToken));
    }

    private static Result<ClientPackageDetailResponse> NotFound(Guid clientId) =>
        Result<ClientPackageDetailResponse>.Fail(ErrorCodes.ClientNotFound,
            $"Client {clientId} does not exist.");

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

