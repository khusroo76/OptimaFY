using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// A check a client writes for itself. The body is the same shape the global catalogue publishes - the
/// validator, the builder and the intake all read one schema - but there is no catalogue row behind it, so
/// the client is both author and owner: it lives only in this client's configuration and can never be
/// adopted by another.
/// </summary>
public sealed record AuthorClientCheckRequest(
    string? CheckCode,
    string? CheckNameEn,
    string? DefinitionJson,
    string? CheckNameAr = null,
    string? Family = null,
    string? DescriptionEn = null,
    string? DescriptionAr = null);

/// <summary>One line of the client's own check list: what it asks, and how it was authored.</summary>
public sealed record ClientAuthoredCheckResponse(
    Guid Id,
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string Family,
    string Origin,
    int Version,
    string Status,
    string DefinitionJson,
    int FieldCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RetiredAt);

/// <summary>One recorded revision of a client check: what the validator read at that version.</summary>
public sealed record ClientCheckRevisionResponse(
    int Version,
    string Fingerprint,
    string Origin,
    string SnapshotJson,
    DateTimeOffset RecordedAt,
    string RecordedBy);

/// <summary>
/// Client-level check authoring: the second way a check reaches a client. The first is adoption from the global
/// catalogue, copied and frozen; this one is written by the client's own authors, for a question only that
/// client asks.
/// <para>
/// Both ends in the same table and the same frozen-copy contract, so validation, intake and case snapshots do not
/// care where a check came from - only <see cref="ClientCheckOrigin"/> remembers, and a catalogue copy can never be
/// revised here (it is re-adopted instead), while an authored check can never be adopted by another client.
/// </para>
/// <para>
/// A revision is a new version of the same row, with the previous body captured in
/// <see cref="ClientCheckDefinitionVersion"/>. A check is retired, never deleted: submissions already validated
/// against it must stay explainable.
/// </para>
/// </summary>
public sealed class ClientCheckAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly ICheckOptionSource _options;

    public ClientCheckAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        ICurrentUser currentUser,
        ICheckOptionSource options)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _options = options;
    }

    /// <summary>Every check the client holds, catalogue copies and authored alike, in code order.</summary>
    public async Task<Result<IReadOnlyList<ClientAuthoredCheckResponse>>> ListAsync(
        Guid clientId,
        bool includeRetired,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<IReadOnlyList<ClientAuthoredCheckResponse>>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var query = _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == clientId);

        if (!includeRetired)
        {
            query = query.Where(row => row.Status == ConfigurationStatus.Active);
        }

        var checks = await query.OrderBy(row => row.CheckCode).ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<ClientAuthoredCheckResponse>>.Ok(
            checks.Select(Project).ToArray());
    }

    /// <summary>One check by code, with the body the validator currently reads.</summary>
    public async Task<Result<ClientAuthoredCheckResponse>> GetAsync(
        Guid clientId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var row = await FindAsync(clientId, checkCode, cancellationToken);

        return row is null
            ? Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientCheckNotFound,
                $"Client {clientId} has no active check '{checkCode}'.")
            : Result<ClientAuthoredCheckResponse>.Ok(Project(row));
    }

    /// <summary>
    /// Writes a check for this client alone. The body is validated and its <c>optionsFrom</c> references are frozen
    /// exactly as a catalogued check is published - one contract, two doors - so a dropdown borrowed from the
    /// reference data reads the same wherever the check came from.
    /// </summary>
    public async Task<Result<ClientAuthoredCheckResponse>> AuthorAsync(
        Guid clientId,
        AuthorClientCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before authoring a check.");
        }

        if (!CoreCheckDefinition.IsValidCode(request.CheckCode))
        {
            return Result<ClientAuthoredCheckResponse>.Fail(AppError.Validation(
                "checkCode",
                $"A check code of 1-{CoreCheckDefinition.MaxCheckCodeLength} letters, digits, '_', '-' or '.' is required."));
        }

        var code = CoreCheckDefinition.Normalize(request.CheckCode);
        var name = (request.CheckNameEn ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(AppError.Validation(
                "checkNameEn",
                "A check name is required."));
        }

        var existing = await _db.ClientCheckDefinitions
            .AnyAsync(row => row.ClientId == clientId
                && row.CheckCode == code
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        if (existing)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientCheckCodeExists,
                $"Client '{client.ClientCode}' already has an active check '{code}'.");
        }

        var prepared = await PrepareAsync(request, code, cancellationToken);

        if (prepared.IsFailure)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(prepared.Error!);
        }

        var body = prepared.Value;
        var now = _clock.UtcNow;

        var row = ClientCheckDefinition.Adopt(
            clientId,
            sourceCheckDefinitionId: Guid.Empty,
            sourceVersion: 0,
            code,
            name,
            body.Json,
            _currentUser.SubjectName,
            now,
            request.CheckNameAr,
            body.Family,
            ClientCheckOrigin.Authored,
            version: 1,
            request.DescriptionEn,
            request.DescriptionAr);

        _db.ClientCheckDefinitions.Add(row);

        _db.ClientCheckDefinitionVersions.Add(ClientCheckDefinitionVersion.Capture(
            row.Id, row.Version, body.Json, body.Fingerprint, ClientCheckOrigin.Authored, now,
            _currentUser.SubjectName));

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Check,
            row.Id,
            row.CheckCode,
            fromVersion: 0,
            toVersion: row.Version,
            ConfigurationChangeType.Authored,
            body.Json,
            now,
            _currentUser.SubjectName));

        _audit.Record(UserAuditActions.ClientCheckAuthored, AuditEntityTypes.Client, clientId,
            $"{client.ClientCode} authored check '{row.CheckCode}' v{row.Version} " +
            $"({body.FieldCount} fields, family '{body.Family}').");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientAuthoredCheckResponse>.Ok(Project(row));
    }


    /// <summary>
    /// A new version of an authored check, in place: the row keeps its id - so nothing that pinned the check
    /// changes identity - while the previous body survives in the revision log. A catalogue copy has no revision
    /// path here: it moves by re-adopting a newer published version, which is the catalogue's decision, not the
    /// client's.
    /// </summary>
    public async Task<Result<ClientAuthoredCheckResponse>> ReviseAsync(
        Guid clientId,
        string checkCode,
        AuthorClientCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before revising a check.");
        }

        var row = await FindAsync(clientId, checkCode, cancellationToken);

        if (row is null)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientCheckNotFound,
                $"Client '{client.ClientCode}' has no active check '{checkCode}'.");
        }

        if (row.Origin != ClientCheckOrigin.Authored)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(ErrorCodes.ClientCheckNotAuthored,
                $"Check '{row.CheckCode}' was adopted from the catalogue, so it is revised by adopting a newer " +
                "published version - not by editing the copy.");
        }

        var name = (request.CheckNameEn ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(AppError.Validation(
                "checkNameEn",
                "A check name is required."));
        }

        var prepared = await PrepareAsync(request, row.CheckCode, cancellationToken);

        if (prepared.IsFailure)
        {
            return Result<ClientAuthoredCheckResponse>.Fail(prepared.Error!);
        }

        var body = prepared.Value;
        var now = _clock.UtcNow;
        var previous = row.Version;

        row.Revise(
            name,
            body.Json,
            now,
            request.CheckNameAr,
            body.Family,
            request.DescriptionEn,
            request.DescriptionAr);

        _db.ClientCheckDefinitionVersions.Add(ClientCheckDefinitionVersion.Capture(
            row.Id, row.Version, body.Json, body.Fingerprint, ClientCheckOrigin.Authored, now,
            _currentUser.SubjectName));

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Check,
            row.Id,
            row.CheckCode,
            previous,
            row.Version,
            ConfigurationChangeType.Revised,
            body.Json,
            now,
            _currentUser.SubjectName));

        _audit.Record(UserAuditActions.ClientCheckRevised, AuditEntityTypes.Client, clientId,
            $"{client.ClientCode} revised check '{row.CheckCode}' v{previous} -> v{row.Version}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientAuthoredCheckResponse>.Ok(Project(row));
    }


    /// <summary>
    /// Retires an authored check: it stops being offered to intake, and nothing is deleted. A submission already
    /// validated against it therefore still has a body to point at.
    /// </summary>
    public async Task<Result> RetireAsync(
        Guid clientId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result.Fail(ErrorCodes.ClientNotFound, $"Client {clientId} does not exist.");
        }

        var row = await FindAsync(clientId, checkCode, cancellationToken);

        if (row is null)
        {
            return Result.Fail(ErrorCodes.ClientCheckNotFound,
                $"Client '{client.ClientCode}' has no active check '{checkCode}'.");
        }

        if (row.Origin != ClientCheckOrigin.Authored)
        {
            return Result.Fail(ErrorCodes.ClientCheckNotAuthored,
                $"Check '{row.CheckCode}' was adopted from the catalogue; retire it through the client " +
                "configuration route so the catalogue copy is handled the same way as every other adoption.");
        }

        var now = _clock.UtcNow;

        row.Retire(now);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Check,
            row.Id,
            row.CheckCode,
            row.Version,
            toVersion: 0,
            ConfigurationChangeType.Retired,
            row.DefinitionJson,
            now,
            _currentUser.SubjectName));

        _audit.Record(UserAuditActions.ClientCheckRetired, AuditEntityTypes.Client, clientId,
            $"{client.ClientCode} retired authored check '{row.CheckCode}' v{row.Version}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }

    /// <summary>Every recorded revision of a check, newest first: the config history an audit replays.</summary>
    public async Task<Result<IReadOnlyList<ClientCheckRevisionResponse>>> ListRevisionsAsync(
        Guid clientId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<IReadOnlyList<ClientCheckRevisionResponse>>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var code = (checkCode ?? string.Empty).Trim();

        var check = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == clientId
                && row.CheckCode == code)
            .OrderByDescending(row => row.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (check is null)
        {
            return Result<IReadOnlyList<ClientCheckRevisionResponse>>.Fail(ErrorCodes.ClientCheckNotFound,
                $"Client '{client.ClientCode}' has no check '{code}'.");
        }

        var revisions = await _db.ClientCheckDefinitionVersions.AsNoTracking()
            .Where(version => version.ClientCheckDefinitionId == check.Id)
            .OrderByDescending(version => version.Version)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<ClientCheckRevisionResponse>>.Ok(revisions
            .Select(version => new ClientCheckRevisionResponse(
                version.Version,
                version.Fingerprint,
                version.Origin.ToString(),
                version.SnapshotJson,
                version.RecordedAt,
                version.RecordedBy))
            .ToArray());
    }


    /// <summary>The active row for a code, tracked - the callers here change it.</summary>
    private Task<ClientCheckDefinition?> FindAsync(
        Guid clientId,
        string? checkCode,
        CancellationToken cancellationToken)
    {
        var code = (checkCode ?? string.Empty).Trim();

        return _db.ClientCheckDefinitions
            .FirstOrDefaultAsync(row => row.ClientId == clientId
                && row.CheckCode == code
                && row.Status == ConfigurationStatus.Active, cancellationToken);
    }

    /// <summary>
    /// The body as it will be stored: validated by the one validator, its <c>optionsFrom</c> references frozen
    /// into real options, and fingerprinted so two submissions of the same schema agree.
    /// </summary>
    private async Task<Result<PreparedBody>> PrepareAsync(
        AuthorClientCheckRequest request,
        string checkCode,
        CancellationToken cancellationToken)
    {
        var parsed = CheckDefinitionValidator.ParseForPublish(request.DefinitionJson);

        if (parsed.IsFailure)
        {
            return Result<PreparedBody>.Fail(parsed.Error!);
        }

        if (!string.Equals(parsed.Value.Code, checkCode, StringComparison.OrdinalIgnoreCase))
        {
            return Result<PreparedBody>.Fail(AppError.Validation(
                "code",
                $"The body declares code '{parsed.Value.Code}' but this check is '{checkCode}'."));
        }

        var resolved = await parsed.Value.ResolveOptionsAsync(_options, cancellationToken);

        if (resolved.IsFailure)
        {
            return Result<PreparedBody>.Fail(ErrorCodes.LookupSetUnknown,
                "The body asks for options from " +
                string.Join(", ", resolved.MissingSets.Select(set => "'" + set + "'")) +
                ", which the platform does not hold or holds no active rows for. Correct the set key, or add " +
                "the rows to the reference data, before saving.");
        }

        if (string.IsNullOrWhiteSpace(request.Family))
        {
            return Result<PreparedBody>.Fail(ErrorCodes.CheckFamilyMissing,
                $"Check '{checkCode}' must declare a family (Education, Employment, or any family the client " +
                "uses) before it can be saved.");
        }

        var json = resolved.Schema.ToCanonicalJson();

        return Result<PreparedBody>.Ok(new PreparedBody(
            json,
            WorkflowDefinitionRules.Fingerprint(json),
            resolved.Schema.Fields.Count,
            CheckFamily.Normalise(request.Family)));
    }

    private static ClientAuthoredCheckResponse Project(ClientCheckDefinition row) => new(
        row.Id,
        row.CheckCode,
        row.CheckNameEn,
        row.CheckNameAr,
        string.IsNullOrWhiteSpace(row.Family) ? CheckFamily.FromCheckCode(row.CheckCode) : row.Family,
        row.Origin.ToString(),
        row.Version,
        row.Status.ToString(),
        row.DefinitionJson,
        FieldCount(row.DefinitionJson),
        row.CreatedAt,
        row.RetiredAt);

    /// <summary>How many fields a stored body declares; zero when it cannot be read, never an exception.</summary>
    private static int FieldCount(string definitionJson)
    {
        var parsed = CheckDefinitionValidator.ParseStored(definitionJson);

        return parsed.IsSuccess ? parsed.Value.Fields.Count : 0;
    }

    private sealed record PreparedBody(string Json, string Fingerprint, int FieldCount, string Family);
}

