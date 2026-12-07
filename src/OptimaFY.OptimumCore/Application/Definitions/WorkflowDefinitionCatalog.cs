using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Definitions;

public sealed record CreateWorkflowDefinitionRequest(
    string? DefinitionId,
    string? WorkflowName,
    string? Description);

public sealed record PublishWorkflowVersionRequest(string? WorkflowJson);

public sealed record WorkflowVersionSummary(
    int Version,
    string Fingerprint,
    int ActivityCount,
    DateTimeOffset PublishedAt,
    string PublishedBy);

public sealed record WorkflowDefinitionResponse(
    string DefinitionId,
    string WorkflowName,
    string Description,
    string Status,
    int CurrentVersion,
    IReadOnlyList<WorkflowVersionSummary> Versions,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? PublishedAt);

/// <summary>A body plus its fingerprint: what an adopter receives, and what CaseEngine fetches.</summary>
public sealed record WorkflowVersionResponse(
    string DefinitionId,
    int Version,
    string Fingerprint,
    int ActivityCount,
    string WorkflowJson,
    DateTimeOffset PublishedAt,
    string PublishedBy);

/// <summary>One line of the manifest: the fingerprint only, so a boot check stays cheap.</summary>
public sealed record WorkflowManifestEntry(string DefinitionId, int Version, string Fingerprint);

/// <summary>
/// The global workflow design catalogue - the <em>authoring</em> side of the split.
/// <para>
/// OptimumCore stores, validates and versions the JSON. It does not execute it, and it never writes to
/// a tenant's Elsa tables: the projection is CaseEngine's business. Publishing is append-only, so a
/// client copy taken from version N keeps meaning exactly what it meant when it was taken.
/// </para>
/// </summary>
public sealed class WorkflowDefinitionCatalog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IInFlightCaseGateway _cases;

    public WorkflowDefinitionCatalog(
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

    public async Task<PagedResponse<WorkflowDefinitionResponse>> ListAsync(
        string? search,
        string? status,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var definitions = _db.WorkflowDefinitions.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();

            definitions = definitions.Where(definition =>
                definition.DefinitionId.Contains(term)
                || definition.WorkflowName.Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<DefinitionStatus>(status, ignoreCase: true, out var parsed))
        {
            definitions = definitions.Where(definition => definition.Status == parsed);
        }

        var window = await definitions
            .OrderBy(definition => definition.DefinitionId)
            .ToPagedResponseAsync(page, cancellationToken);

        return new PagedResponse<WorkflowDefinitionResponse>(
            await ProjectAsync(window.Items, cancellationToken),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    public async Task<Result<WorkflowDefinitionResponse>> GetAsync(
        string definitionId,
        CancellationToken cancellationToken = default)
    {
        var definition = await _db.WorkflowDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.DefinitionId == definitionId, cancellationToken);

        return definition is null
            ? Result<WorkflowDefinitionResponse>.Fail(ErrorCodes.WorkflowDefinitionNotFound,
                $"Workflow definition '{definitionId}' does not exist.")
            : Result<WorkflowDefinitionResponse>.Ok(
                (await ProjectAsync([definition], cancellationToken))[0]);
    }

    /// <summary>Creates the header. A definition is a draft until its first version is published.</summary>
    public async Task<Result<WorkflowDefinitionResponse>> CreateAsync(
        CreateWorkflowDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        var definitionId = (request.DefinitionId ?? string.Empty).Trim();

        if (definitionId.Length == 0
            || definitionId.Length > CoreWorkflowDefinition.MaxDefinitionIdLength
            || !definitionId.All(character =>
                char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
        {
            return Result<WorkflowDefinitionResponse>.Fail(AppError.Validation(
                nameof(request.DefinitionId),
                $"A definition id of 1-{CoreWorkflowDefinition.MaxDefinitionIdLength} letters, digits, " +
                "'-', '_' or '.' is required."));
        }

        if (string.IsNullOrWhiteSpace(request.WorkflowName))
        {
            return Result<WorkflowDefinitionResponse>.Fail(AppError.Validation(
                nameof(request.WorkflowName), "A workflow name is required."));
        }

        if (await _db.WorkflowDefinitions.AnyAsync(
                entity => entity.DefinitionId == definitionId, cancellationToken))
        {
            return Result<WorkflowDefinitionResponse>.Fail(ErrorCodes.WorkflowDefinitionExists,
                $"Workflow definition '{definitionId}' already exists.");
        }

        var definition = CoreWorkflowDefinition.Create(
            definitionId, request.WorkflowName, request.Description ?? string.Empty, _clock.UtcNow);

        _db.WorkflowDefinitions.Add(definition);

        _audit.Record(UserAuditActions.WorkflowDefinitionCreated, AuditEntityTypes.WorkflowDefinition,
            null, $"Workflow definition '{definitionId}' created as a draft.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<WorkflowDefinitionResponse>.Ok(
            (await ProjectAsync([definition], cancellationToken))[0]);
    }

    /// <summary>
    /// Validates and publishes a new immutable version. The body is admitted only if every activity is
    /// in the pinned vocabulary (<see cref="WorkflowDefinitionRules"/>), which is what keeps an authored
    /// document inside the set of graphs CaseEngine can materialise.
    /// </summary>
    public async Task<Result<WorkflowVersionResponse>> PublishAsync(
        string definitionId,
        PublishWorkflowVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        var definition = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(entity => entity.DefinitionId == definitionId, cancellationToken);

        if (definition is null)
        {
            return Result<WorkflowVersionResponse>.Fail(ErrorCodes.WorkflowDefinitionNotFound,
                $"Workflow definition '{definitionId}' does not exist.");
        }

        var shape = WorkflowDefinitionRules.Validate(request.WorkflowJson);

        if (shape.IsFailure)
        {
            return Result<WorkflowVersionResponse>.Fail(shape.Error!);
        }

        var now = _clock.UtcNow;
        var version = definition.CurrentVersion + 1;

        var row = CoreWorkflowDefinitionVersion.Publish(
            definitionId,
            version,
            request.WorkflowJson!,
            shape.Value.Fingerprint,
            shape.Value.ActivityCount,
            now,
            _currentUser.SubjectName);

        definition.Publish(version, now);

        _db.WorkflowDefinitionVersions.Add(row);

        _audit.Record(UserAuditActions.WorkflowDefinitionPublished, AuditEntityTypes.WorkflowDefinition,
            null,
            $"Workflow definition '{definitionId}' published as version {version} " +
            $"({shape.Value.ActivityCount} activities, fingerprint {shape.Value.Fingerprint[..12]}).");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<WorkflowVersionResponse>.Ok(new WorkflowVersionResponse(
            definitionId, version, row.Fingerprint, row.ActivityCount, row.WorkflowJson,
            row.PublishedAt, row.PublishedBy));
    }

    /// <summary>The immutable body. This is what the internal definition route serves.</summary>
    public async Task<Result<WorkflowVersionResponse>> GetVersionAsync(
        string definitionId,
        int version,
        CancellationToken cancellationToken = default)
    {
        var row = await _db.WorkflowDefinitionVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.DefinitionId == definitionId && entity.Version == version,
                cancellationToken);

        return row is null
            ? Result<WorkflowVersionResponse>.Fail(ErrorCodes.WorkflowVersionUnknown,
                $"Workflow definition '{definitionId}' has no version {version}.")
            : Result<WorkflowVersionResponse>.Ok(new WorkflowVersionResponse(
                row.DefinitionId, row.Version, row.Fingerprint, row.ActivityCount, row.WorkflowJson,
                row.PublishedAt, row.PublishedBy));
    }

    /// <summary>
    /// Fingerprints only. The boot-time drift check compares these against the projections CaseEngine
    /// built, so it can prove agreement without shipping every body over the wire.
    /// </summary>
    public async Task<WorkflowManifestEntry[]> ManifestAsync(CancellationToken cancellationToken = default)
    {
        var current = await _db.WorkflowDefinitions.AsNoTracking()
            .Where(definition => definition.CurrentVersion > 0)
            .Select(definition => new { definition.DefinitionId, definition.CurrentVersion })
            .ToArrayAsync(cancellationToken);

        if (current.Length == 0)
        {
            return [];
        }

        var ids = current.Select(row => row.DefinitionId).ToArray();

        var fingerprints = await _db.WorkflowDefinitionVersions.AsNoTracking()
            .Where(version => ids.Contains(version.DefinitionId))
            .ToDictionaryAsync(
                version => (version.DefinitionId, version.Version),
                version => version.Fingerprint,
                cancellationToken);

        return current
            .Select(row => new WorkflowManifestEntry(
                row.DefinitionId,
                row.CurrentVersion,
                fingerprints.GetValueOrDefault((row.DefinitionId, row.CurrentVersion)) ?? string.Empty))
            .OrderBy(entry => entry.DefinitionId, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Retires a global workflow definition: no client may adopt it any more, and nothing new can be
    /// bound to it. Refused while an in-flight case is still running it - including a case that cannot
    /// prove which definition it runs, because such a case may be on this one. Idempotent.
    /// </summary>
    public async Task<Result<WorkflowDefinitionResponse>> RetireAsync(
        string definitionId,
        CancellationToken cancellationToken = default)
    {
        var definition = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(entity => entity.DefinitionId == definitionId, cancellationToken);

        if (definition is null)
        {
            return Result<WorkflowDefinitionResponse>.Fail(ErrorCodes.WorkflowDefinitionNotFound,
                $"Workflow definition '{definitionId}' does not exist.");
        }

        if (definition.Status == DefinitionStatus.Retired)
        {
            return Result<WorkflowDefinitionResponse>.Ok(
                (await ProjectAsync([definition], cancellationToken))[0]);
        }

        var inFlight = await _cases.GetAsync(
            new InFlightCaseQuery(DefinitionId: definition.DefinitionId), cancellationToken);

        if (inFlight.IsFailure)
        {
            return Result<WorkflowDefinitionResponse>.Fail(inFlight.Error!);
        }

        if (inFlight.Value.Count > 0)
        {
            return Result<WorkflowDefinitionResponse>.Fail(ErrorCodes.DefinitionInUse,
                $"Workflow definition '{definition.DefinitionId}' cannot be retired: " +
                $"{inFlight.Value.Count} case(s) are still in flight on it " +
                "(or cannot prove which definition they run).");
        }

        definition.Retire(_clock.UtcNow);

        _audit.Record(UserAuditActions.WorkflowDefinitionRetired, AuditEntityTypes.WorkflowDefinition,
            null, $"Workflow definition '{definition.DefinitionId}' retired.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<WorkflowDefinitionResponse>.Ok((await ProjectAsync([definition], cancellationToken))[0]);
    }

    private sealed record VersionRow(
        string DefinitionId,
        int Version,
        string Fingerprint,
        int ActivityCount,
        DateTimeOffset PublishedAt,
        string PublishedBy);

    private async Task<WorkflowDefinitionResponse[]> ProjectAsync(
        IReadOnlyList<CoreWorkflowDefinition> definitions,
        CancellationToken cancellationToken)
    {
        if (definitions.Count == 0)
        {
            return [];
        }

        var ids = definitions.Select(definition => definition.DefinitionId).ToArray();

        var rows = await _db.WorkflowDefinitionVersions.AsNoTracking()
            .Where(version => ids.Contains(version.DefinitionId))
            .OrderByDescending(version => version.Version)
            .Select(version => new VersionRow(
                version.DefinitionId, version.Version, version.Fingerprint, version.ActivityCount,
                version.PublishedAt, version.PublishedBy))
            .ToArrayAsync(cancellationToken);

        var byDefinition = rows
            .GroupBy(row => row.DefinitionId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<WorkflowVersionSummary>)group
                    .Select(row => new WorkflowVersionSummary(
                        row.Version, row.Fingerprint, row.ActivityCount, row.PublishedAt, row.PublishedBy))
                    .ToArray(),
                StringComparer.Ordinal);

        return definitions.Select(definition => new WorkflowDefinitionResponse(
            definition.DefinitionId,
            definition.WorkflowName,
            definition.Description,
            definition.Status.ToString(),
            definition.CurrentVersion,
            byDefinition.GetValueOrDefault(definition.DefinitionId) ?? [],
            definition.CreatedAt,
            definition.UpdatedAt,
            definition.PublishedAt)).ToArray();
    }
}
