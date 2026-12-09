using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Definitions;

public sealed record CreateCheckDefinitionRequest(
    string? CheckCode,
    string? CheckNameEn,
    string? DescriptionEn,
    string? CheckNameAr = null,
    string? DescriptionAr = null,
    string? Family = null);

/// <summary>
/// A new immutable version. <see cref="Family"/> may be supplied (or re-supplied) here; publishing is
/// where a family becomes mandatory, so a draft can exist before the check has been classified.
/// </summary>
public sealed record PublishCheckVersionRequest(string? DefinitionJson, string? Family = null);

public sealed record CheckVersionSummary(
    int Version,
    string Fingerprint,
    int FieldCount,
    DateTimeOffset PublishedAt,
    string PublishedBy);

public sealed record CheckDefinitionResponse(
    Guid Id,
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string DescriptionEn,
    string? DescriptionAr,
    string Family,
    string Status,
    int CurrentVersion,
    IReadOnlyList<CheckVersionSummary> Versions,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CheckVersionResponse(
    Guid CheckDefinitionId,
    string CheckCode,
    int Version,
    string Fingerprint,
    int FieldCount,
    string Family,
    string DefinitionJson,
    DateTimeOffset PublishedAt,
    string PublishedBy);

/// <summary>One line of the check manifest: the fingerprint only.</summary>
public sealed record CheckManifestEntry(string CheckCode, int Version, string Fingerprint);

/// <summary>
/// The global check design catalogue. A check is authored once here, published as immutable versions,
/// and then <em>copied</em> onto the clients that adopt it. Nothing a client does reaches back into
/// this table, and nothing published here changes a copy that already exists.
/// </summary>
public sealed class CheckDefinitionCatalog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IInFlightCaseGateway _cases;
    private readonly ICheckOptionSource _options;

    public CheckDefinitionCatalog(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        ICurrentUser currentUser,
        IInFlightCaseGateway cases,
        ICheckOptionSource options)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _cases = cases;
        _options = options;
    }

    public async Task<PagedResponse<CheckDefinitionResponse>> ListAsync(
        string? search,
        string? status,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var checks = _db.CheckDefinitions.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var folded = CoreCheckDefinition.Normalize(term);

            checks = checks.Where(check =>
                check.CheckCodeNormalized.Contains(folded) || check.CheckNameEn.Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<DefinitionStatus>(status, ignoreCase: true, out var parsed))
        {
            checks = checks.Where(check => check.Status == parsed);
        }

        var window = await checks
            .OrderBy(check => check.CheckCode)
            .ToPagedResponseAsync(page, cancellationToken);

        return new PagedResponse<CheckDefinitionResponse>(
            await ProjectAsync(window.Items, cancellationToken),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    public async Task<Result<CheckDefinitionResponse>> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var check = await _db.CheckDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        return check is null
            ? Result<CheckDefinitionResponse>.Fail(ErrorCodes.CheckDefinitionNotFound,
                $"Check definition {id} does not exist.")
            : Result<CheckDefinitionResponse>.Ok((await ProjectAsync([check], cancellationToken))[0]);
    }

    public async Task<Result<CheckDefinitionResponse>> CreateAsync(
        CreateCheckDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = CoreCheckDefinition.Normalize(request.CheckCode);

        if (!CoreCheckDefinition.IsValidCode(code))
        {
            return Result<CheckDefinitionResponse>.Fail(AppError.Validation(
                nameof(request.CheckCode),
                $"A check code of 1-{CoreCheckDefinition.MaxCheckCodeLength} letters, digits, '_', '-' or '.' is required."));
        }

        if (string.IsNullOrWhiteSpace(request.CheckNameEn))
        {
            return Result<CheckDefinitionResponse>.Fail(AppError.Validation(
                nameof(request.CheckNameEn), "A check name is required."));
        }

        if (await _db.CheckDefinitions.AnyAsync(
                entity => entity.CheckCodeNormalized == code, cancellationToken))
        {
            return Result<CheckDefinitionResponse>.Fail(ErrorCodes.CheckCodeExists,
                $"Check definition '{code}' already exists.");
        }

        var check = CoreCheckDefinition.Create(
            code,
            request.CheckNameEn,
            request.DescriptionEn ?? string.Empty,
            _clock.UtcNow,
            request.CheckNameAr,
            request.DescriptionAr,
            request.Family);

        _db.CheckDefinitions.Add(check);

        _audit.Record(UserAuditActions.CheckDefinitionCreated, AuditEntityTypes.CheckDefinition, check.Id,
            $"Check definition '{check.CheckCode}' created as a draft.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckDefinitionResponse>.Ok((await ProjectAsync([check], cancellationToken))[0]);
    }

    /// <summary>
    /// Validates the body structurally and publishes it as the next immutable version. The canonical
    /// form is stored, so two submissions of the same schema produce the same fingerprint.
    /// </summary>
    public async Task<Result<CheckVersionResponse>> PublishAsync(
        Guid id,
        PublishCheckVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        var check = await _db.CheckDefinitions
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        if (check is null)
        {
            return Result<CheckVersionResponse>.Fail(ErrorCodes.CheckDefinitionNotFound,
                $"Check definition {id} does not exist.");
        }

        var parsed = CheckDefinitionValidator.ParseForPublish(request.DefinitionJson);

        if (parsed.IsFailure)
        {
            return Result<CheckVersionResponse>.Fail(parsed.Error!);
        }

        if (!string.Equals(parsed.Value.Code, check.CheckCode, StringComparison.OrdinalIgnoreCase))
        {
            return Result<CheckVersionResponse>.Fail(AppError.Validation(
                "code",
                $"The body declares code '{parsed.Value.Code}' but this definition is '{check.CheckCode}'."));
        }

        // A dropdown that names a set borrows its options from the reference data. Resolving here - once, at
        // publish - is what makes the version immutable in the way that matters: the options are frozen into the
        // stored body, so renaming a document type tomorrow cannot change what this version asks today. A set the
        // platform does not hold is a refusal, not an empty picker.
        var resolved = await parsed.Value.ResolveOptionsAsync(_options, cancellationToken);

        if (resolved.IsFailure)
        {
            return Result<CheckVersionResponse>.Fail(ErrorCodes.LookupSetUnknown,
                "The body asks for options from " +
                string.Join(", ", resolved.MissingSets.Select(set => "'" + set + "'")) +
                ", which the platform does not hold or holds no active rows for. Correct the set key, or add " +
                "the rows to the reference data, before publishing.");
        }

        var schema = resolved.Schema;

        // Families are open data (D1), but a check with no family cannot be grouped in a report, so the
        // family gate belongs here - at publish - rather than surfacing as an ungrouped row on a live case.
        var family = CheckFamily.Normalise(
            new[] { request.Family, check.Family }
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)));

        if (string.IsNullOrWhiteSpace(request.Family) && string.IsNullOrWhiteSpace(check.Family))
        {
            return Result<CheckVersionResponse>.Fail(ErrorCodes.CheckFamilyMissing,
                $"Check definition '{check.CheckCode}' must declare a family (Education, Employment, or any " +
                "family the client uses) before it can be published.");
        }

        var canonical = schema.ToCanonicalJson();
        var now = _clock.UtcNow;
        var version = check.CurrentVersion + 1;

        var row = CoreCheckDefinitionVersion.Publish(
            check.Id,
            version,
            canonical,
            WorkflowDefinitionRules.Fingerprint(canonical),
            schema.Fields.Count,
            now,
            _currentUser.SubjectName,
            family);

        check.Publish(version, now, family);

        _db.CheckDefinitionVersions.Add(row);

        _audit.Record(UserAuditActions.CheckDefinitionPublished, AuditEntityTypes.CheckDefinition, check.Id,
            $"Check definition '{check.CheckCode}' published as version {version} " +
            $"({schema.Fields.Count} fields, family '{family}').");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckVersionResponse>.Ok(new CheckVersionResponse(
            check.Id, check.CheckCode, version, row.Fingerprint, row.FieldCount, row.Family,
            row.DefinitionJson, row.PublishedAt, row.PublishedBy));
    }

    public async Task<Result<CheckVersionResponse>> GetVersionAsync(
        Guid id,
        int version,
        CancellationToken cancellationToken = default)
    {
        var check = await _db.CheckDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        if (check is null)
        {
            return Result<CheckVersionResponse>.Fail(ErrorCodes.CheckDefinitionNotFound,
                $"Check definition {id} does not exist.");
        }

        var row = await _db.CheckDefinitionVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.CheckDefinitionId == id && entity.Version == version,
                cancellationToken);

        return row is null
            ? Result<CheckVersionResponse>.Fail(ErrorCodes.CheckDefinitionVersionUnknown,
                $"Check definition '{check.CheckCode}' has no version {version}.")
            : Result<CheckVersionResponse>.Ok(new CheckVersionResponse(
                check.Id, check.CheckCode, row.Version, row.Fingerprint, row.FieldCount,
                row.Family, row.DefinitionJson, row.PublishedAt, row.PublishedBy));
    }

    /// <summary>
    /// Retires a global check definition: no client may adopt it any more. Refused while an in-flight case
    /// is still running it - including a case that cannot prove which checks it runs, because such a case
    /// may be on this one. Idempotent.
    /// </summary>
    public async Task<Result<CheckDefinitionResponse>> RetireAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var check = await _db.CheckDefinitions
            .FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

        if (check is null)
        {
            return Result<CheckDefinitionResponse>.Fail(ErrorCodes.CheckDefinitionNotFound,
                $"Check definition {id} does not exist.");
        }

        if (check.Status == DefinitionStatus.Retired)
        {
            return Result<CheckDefinitionResponse>.Ok((await ProjectAsync([check], cancellationToken))[0]);
        }

        var inFlight = await _cases.GetAsync(
            new InFlightCaseQuery(CheckCode: check.CheckCode), cancellationToken);

        if (inFlight.IsFailure)
        {
            return Result<CheckDefinitionResponse>.Fail(inFlight.Error!);
        }

        if (inFlight.Value.Count > 0)
        {
            return Result<CheckDefinitionResponse>.Fail(ErrorCodes.DefinitionInUse,
                $"Check definition '{check.CheckCode}' cannot be retired: " +
                $"{inFlight.Value.Count} case(s) are still in flight on it " +
                "(or cannot prove which checks they run).");
        }

        check.Retire(_clock.UtcNow);

        _audit.Record(UserAuditActions.CheckDefinitionRetired, AuditEntityTypes.CheckDefinition,
            check.Id, $"Check definition '{check.CheckCode}' retired.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckDefinitionResponse>.Ok((await ProjectAsync([check], cancellationToken))[0]);
    }

    /// <summary>Fingerprints of every published check, by code: the boot-time drift check's input.</summary>
    public async Task<CheckManifestEntry[]> ManifestAsync(CancellationToken cancellationToken = default)
    {
        var current = await _db.CheckDefinitions.AsNoTracking()
            .Where(check => check.CurrentVersion > 0)
            .Select(check => new { check.Id, check.CheckCode, check.CurrentVersion })
            .ToArrayAsync(cancellationToken);

        if (current.Length == 0)
        {
            return [];
        }

        var ids = current.Select(row => row.Id).ToArray();

        var fingerprints = await _db.CheckDefinitionVersions.AsNoTracking()
            .Where(version => ids.Contains(version.CheckDefinitionId))
            .ToDictionaryAsync(
                version => (version.CheckDefinitionId, version.Version),
                version => version.Fingerprint,
                cancellationToken);

        return current
            .Select(row => new CheckManifestEntry(
                row.CheckCode,
                row.CurrentVersion,
                fingerprints.GetValueOrDefault((row.Id, row.CurrentVersion)) ?? string.Empty))
            .OrderBy(entry => entry.CheckCode, StringComparer.Ordinal)
            .ToArray();
    }

    private sealed record VersionRow(
        Guid CheckDefinitionId,
        int Version,
        string Fingerprint,
        int FieldCount,
        DateTimeOffset PublishedAt,
        string PublishedBy);

    private async Task<CheckDefinitionResponse[]> ProjectAsync(
        IReadOnlyList<CoreCheckDefinition> checks,
        CancellationToken cancellationToken)
    {
        if (checks.Count == 0)
        {
            return [];
        }

        var ids = checks.Select(check => check.Id).ToArray();

        var rows = await _db.CheckDefinitionVersions.AsNoTracking()
            .Where(version => ids.Contains(version.CheckDefinitionId))
            .OrderByDescending(version => version.Version)
            .Select(version => new VersionRow(
                version.CheckDefinitionId, version.Version, version.Fingerprint, version.FieldCount,
                version.PublishedAt, version.PublishedBy))
            .ToArrayAsync(cancellationToken);

        var byDefinition = rows
            .GroupBy(row => row.CheckDefinitionId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<CheckVersionSummary>)group
                    .Select(row => new CheckVersionSummary(
                        row.Version, row.Fingerprint, row.FieldCount, row.PublishedAt, row.PublishedBy))
                    .ToArray());

        return checks.Select(check => new CheckDefinitionResponse(
            check.Id,
            check.CheckCode,
            check.CheckNameEn,
            check.CheckNameAr,
            check.DescriptionEn,
            check.DescriptionAr,
            check.Family is { Length: > 0 } family ? family : CheckFamily.FromCheckCode(check.CheckCode),
            check.Status.ToString(),
            check.CurrentVersion,
            byDefinition.GetValueOrDefault(check.Id) ?? [],
            check.CreatedAt,
            check.UpdatedAt)).ToArray();
    }
}
