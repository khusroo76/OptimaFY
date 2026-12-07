using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Definitions;

public sealed record CreateCheckPackageRequest(
    string? PackageCode,
    string? PackageNameEn,
    string? DescriptionEn,
    string? PackageNameAr = null,
    string? DescriptionAr = null);

public sealed record PublishCheckPackageVersionRequest(string? DefinitionJson);

public sealed record CheckPackageMemberResponse(string CheckCode, bool IsOptional, decimal? UnitCost);

public sealed record CheckPackageResponse(
    Guid Id,
    string PackageCode,
    string PackageNameEn,
    string? PackageNameAr,
    string DescriptionEn,
    string? DescriptionAr,
    string Status,
    int CurrentVersion,
    decimal CurrentPrice,
    string CurrentCurrency,
    int CurrentCheckCount,
    IReadOnlyList<CheckPackageMemberResponse> Checks,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CheckPackageVersionResponse(
    Guid PackageDefinitionId,
    string PackageCode,
    int Version,
    string Fingerprint,
    int CheckCount,
    decimal Price,
    string Currency,
    IReadOnlyList<CheckPackageMemberResponse> Checks,
    string DefinitionJson,
    DateTimeOffset PublishedAt,
    string PublishedBy);

/// <summary>One line of the package manifest: the fingerprint only.</summary>
public sealed record CheckPackageManifestEntry(string PackageCode, int Version, string Fingerprint);

/// <summary>
/// The global package catalogue. A package is authored once here, published as immutable versions, and
/// then copied onto the clients that adopt it - the same copy-on-adopt rule as a check definition, so
/// re-pricing a package never changes what a client already agreed to pay.
/// <para>
/// Publishing is where a package meets the check catalogue: every member must exist, be published and
/// still be offered, which is what stops a package from selling a check nobody can run.
/// </para>
/// </summary>
public sealed class CheckPackageCatalog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IInFlightCaseGateway _cases;

    public CheckPackageCatalog(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        ICurrentUser currentUser,
        IInFlightCaseGateway cases)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _cases = cases;
    }

    public async Task<PagedResponse<CheckPackageResponse>> ListAsync(
        string? search,
        string? status,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var packages = _db.CheckPackages.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var folded = CoreCheckPackage.Normalize(term);

            packages = packages.Where(package =>
                package.PackageCodeNormalized.Contains(folded) || package.PackageNameEn.Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<DefinitionStatus>(status, ignoreCase: true, out var parsed))
        {
            packages = packages.Where(package => package.Status == parsed);
        }

        var window = await packages
            .OrderBy(package => package.PackageCode)
            .ToPagedResponseAsync(page, cancellationToken);

        return new PagedResponse<CheckPackageResponse>(
            await ProjectAsync(window.Items, cancellationToken),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    public async Task<Result<CheckPackageResponse>> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var package = await _db.CheckPackages.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        return package is null
            ? Result<CheckPackageResponse>.Fail(ErrorCodes.PackageDefinitionNotFound,
                $"Check package {id} does not exist.")
            : Result<CheckPackageResponse>.Ok((await ProjectAsync([package], cancellationToken))[0]);
    }

    public async Task<Result<CheckPackageResponse>> CreateAsync(
        CreateCheckPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = CoreCheckPackage.Normalize(request.PackageCode);

        if (!CoreCheckPackage.IsValidCode(code))
        {
            return Result<CheckPackageResponse>.Fail(AppError.Validation(
                nameof(request.PackageCode),
                $"A package code of 1-{CoreCheckPackage.MaxPackageCodeLength} letters, digits, '_', '-' or '.' is required."));
        }

        if (string.IsNullOrWhiteSpace(request.PackageNameEn))
        {
            return Result<CheckPackageResponse>.Fail(AppError.Validation(
                nameof(request.PackageNameEn), "A package name is required."));
        }

        if (await _db.CheckPackages.AnyAsync(
                entity => entity.PackageCodeNormalized == code, cancellationToken))
        {
            return Result<CheckPackageResponse>.Fail(ErrorCodes.PackageCodeExists,
                $"Check package '{code}' already exists.");
        }

        var package = CoreCheckPackage.Create(
            code,
            request.PackageNameEn,
            request.DescriptionEn ?? string.Empty,
            _clock.UtcNow,
            request.PackageNameAr,
            request.DescriptionAr);

        _db.CheckPackages.Add(package);

        _audit.Record(UserAuditActions.CheckPackageCreated, AuditEntityTypes.CheckPackage, package.Id,
            $"Check package '{package.PackageCode}' created as a draft.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckPackageResponse>.Ok((await ProjectAsync([package], cancellationToken))[0]);
    }

    /// <summary>
    /// Publishes the next immutable version. Two gates live here that a body validator cannot answer:
    /// every member must be a <em>published</em> check of the catalogue, and the body's code must be the
    /// code of the package it is being published onto.
    /// </summary>
    public async Task<Result<CheckPackageVersionResponse>> PublishAsync(
        Guid id,
        PublishCheckPackageVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        var package = await _db.CheckPackages
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        if (package is null)
        {
            return Result<CheckPackageVersionResponse>.Fail(ErrorCodes.PackageDefinitionNotFound,
                $"Check package {id} does not exist.");
        }

        var parsed = CheckPackageValidator.ParseForPublish(request.DefinitionJson);

        if (parsed.IsFailure)
        {
            return Result<CheckPackageVersionResponse>.Fail(parsed.Error!);
        }

        var schema = parsed.Value;

        if (!string.Equals(schema.Code, package.PackageCode, StringComparison.OrdinalIgnoreCase))
        {
            return Result<CheckPackageVersionResponse>.Fail(AppError.Validation(
                "code",
                $"The body declares code '{schema.Code}' but this package is '{package.PackageCode}'."));
        }

        var memberCodes = schema.AllCheckCodes;

        var known = await _db.CheckDefinitions.AsNoTracking()
            .Where(check => memberCodes.Contains(check.CheckCodeNormalized))
            .Select(check => new { check.CheckCode, check.CurrentVersion, check.Status })
            .ToArrayAsync(cancellationToken);

        var unknown = memberCodes
            .Where(code => known.All(row => !string.Equals(row.CheckCode, code, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (unknown.Length > 0)
        {
            return Result<CheckPackageVersionResponse>.Fail(ErrorCodes.PackageInvalid,
                $"The package names check(s) the catalogue does not have: {string.Join(", ", unknown)}.");
        }

        var unusable = known
            .Where(row => row.CurrentVersion == 0 || row.Status == DefinitionStatus.Retired)
            .Select(row => row.CheckCode)
            .ToArray();

        if (unusable.Length > 0)
        {
            return Result<CheckPackageVersionResponse>.Fail(ErrorCodes.CheckNotPublished,
                $"The package names check(s) with no published version or retired: {string.Join(", ", unusable)}.");
        }

        var canonical = schema.ToCanonicalJson();
        var now = _clock.UtcNow;
        var version = package.CurrentVersion + 1;

        var row = CoreCheckPackageVersion.Publish(
            package.Id,
            version,
            canonical,
            WorkflowDefinitionRules.Fingerprint(canonical),
            schema.Checks.Count,
            schema.Price,
            schema.Currency,
            now,
            _currentUser.SubjectName);

        package.Publish(version, now, schema.Price, schema.Currency, schema.Checks.Count);

        _db.CheckPackageVersions.Add(row);

        _audit.Record(UserAuditActions.CheckPackagePublished, AuditEntityTypes.CheckPackage, package.Id,
            $"Check package '{package.PackageCode}' published as version {version} " +
            $"({schema.Checks.Count} checks, {schema.Price} {schema.Currency}).");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckPackageVersionResponse>.Ok(new CheckPackageVersionResponse(
            package.Id,
            package.PackageCode,
            version,
            row.Fingerprint,
            row.CheckCount,
            row.Price,
            row.Currency,
            Members(schema),
            row.DefinitionJson,
            row.PublishedAt,
            row.PublishedBy));
    }

    public async Task<Result<CheckPackageVersionResponse>> GetVersionAsync(
        Guid id,
        int version,
        CancellationToken cancellationToken = default)
    {
        var package = await _db.CheckPackages.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        if (package is null)
        {
            return Result<CheckPackageVersionResponse>.Fail(ErrorCodes.PackageDefinitionNotFound,
                $"Check package {id} does not exist.");
        }

        var row = await _db.CheckPackageVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.PackageDefinitionId == id && entity.Version == version,
                cancellationToken);

        if (row is null)
        {
            return Result<CheckPackageVersionResponse>.Fail(ErrorCodes.CheckDefinitionVersionUnknown,
                $"Check package '{package.PackageCode}' has no version {version}.");
        }

        var schema = CheckPackageSchema.Parse(row.DefinitionJson);

        return Result<CheckPackageVersionResponse>.Ok(new CheckPackageVersionResponse(
            package.Id,
            package.PackageCode,
            row.Version,
            row.Fingerprint,
            row.CheckCount,
            row.Price,
            row.Currency,
            schema is null ? [] : Members(schema),
            row.DefinitionJson,
            row.PublishedAt,
            row.PublishedBy));
    }

    /// <summary>
    /// Withdraws a package from adoption and refuses while an in-flight case still runs one of its checks:
    /// a package that cannot be retired mid-case is what keeps "which checks did we sell?" answerable.
    /// Idempotent.
    /// </summary>
    public async Task<Result<CheckPackageResponse>> RetireAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var package = await _db.CheckPackages
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        if (package is null)
        {
            return Result<CheckPackageResponse>.Fail(ErrorCodes.PackageDefinitionNotFound,
                $"Check package {id} does not exist.");
        }

        if (package.Status == DefinitionStatus.Retired)
        {
            return Result<CheckPackageResponse>.Ok((await ProjectAsync([package], cancellationToken))[0]);
        }

        var current = await _db.CheckPackageVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.PackageDefinitionId == id && entity.Version == package.CurrentVersion,
                cancellationToken);

        var memberCodes = current is null
            ? []
            : CheckPackageSchema.Parse(current.DefinitionJson)?.AllCheckCodes ?? [];

        foreach (var checkCode in memberCodes)
        {
            var inFlight = await _cases.GetAsync(new InFlightCaseQuery(CheckCode: checkCode), cancellationToken);

            if (inFlight.IsFailure)
            {
                return Result<CheckPackageResponse>.Fail(inFlight.Error!);
            }

            if (inFlight.Value.Count > 0)
            {
                return Result<CheckPackageResponse>.Fail(ErrorCodes.PackageInUse,
                    $"Check package '{package.PackageCode}' cannot be retired: {inFlight.Value.Count} " +
                    $"case(s) are still in flight on '{checkCode}' (or cannot prove which checks they run).");
            }
        }

        package.Retire(_clock.UtcNow);

        _audit.Record(UserAuditActions.CheckPackageRetired, AuditEntityTypes.CheckPackage, package.Id,
            $"Check package '{package.PackageCode}' retired.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckPackageResponse>.Ok((await ProjectAsync([package], cancellationToken))[0]);
    }

    /// <summary>Fingerprints of every published package, by code: the boot-time drift check's input.</summary>
    public async Task<CheckPackageManifestEntry[]> ManifestAsync(CancellationToken cancellationToken = default)
    {
        var current = await _db.CheckPackages.AsNoTracking()
            .Where(package => package.CurrentVersion > 0)
            .Select(package => new { package.Id, package.PackageCode, package.CurrentVersion })
            .ToArrayAsync(cancellationToken);

        if (current.Length == 0)
        {
            return [];
        }

        var ids = current.Select(row => row.Id).ToArray();

        var fingerprints = await _db.CheckPackageVersions.AsNoTracking()
            .Where(version => ids.Contains(version.PackageDefinitionId))
            .ToDictionaryAsync(
                version => (version.PackageDefinitionId, version.Version),
                version => version.Fingerprint,
                cancellationToken);

        return current
            .Select(row => new CheckPackageManifestEntry(
                row.PackageCode,
                row.CurrentVersion,
                fingerprints.GetValueOrDefault((row.Id, row.CurrentVersion)) ?? string.Empty))
            .OrderBy(entry => entry.PackageCode, StringComparer.Ordinal)
            .ToArray();
    }

    private static CheckPackageMemberResponse[] Members(CheckPackageSchema schema) => schema.Checks
        .Select(member => new CheckPackageMemberResponse(member.CheckCode, member.IsOptional, member.UnitCost))
        .ToArray();

    private async Task<CheckPackageResponse[]> ProjectAsync(
        IReadOnlyList<CoreCheckPackage> packages,
        CancellationToken cancellationToken)
    {
        if (packages.Count == 0)
        {
            return [];
        }

        var ids = packages.Select(package => package.Id).ToArray();

        var versions = await _db.CheckPackageVersions.AsNoTracking()
            .Where(version => ids.Contains(version.PackageDefinitionId))
            .Select(version => new
            {
                version.PackageDefinitionId,
                version.Version,
                version.DefinitionJson,
            })
            .ToArrayAsync(cancellationToken);

        var latest = versions
            .GroupBy(version => version.PackageDefinitionId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(version => version.Version).First().DefinitionJson);

        return packages.Select(package =>
        {
            var schema = latest.TryGetValue(package.Id, out var json)
                ? CheckPackageSchema.Parse(json)
                : null;

            return new CheckPackageResponse(
                package.Id,
                package.PackageCode,
                package.PackageNameEn,
                package.PackageNameAr,
                package.DescriptionEn,
                package.DescriptionAr,
                package.Status.ToString(),
                package.CurrentVersion,
                package.CurrentPrice,
                package.CurrentCurrency,
                package.CurrentCheckCount,
                schema is null ? [] : Members(schema),
                package.CreatedAt,
                package.UpdatedAt);
        }).ToArray();
    }
}
