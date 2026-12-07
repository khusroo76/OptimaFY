using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>Omit <c>Version</c> to take the newest published one.</summary>
public sealed record AdoptCaseflowRequest(string? DefinitionId, int? Version = null);

public sealed record AdoptCheckRequest(Guid CheckDefinitionId, int? Version = null);

/// <summary>Omitting <c>Version</c> takes the package's newest published version.</summary>
public sealed record AdoptPackageRequest(Guid PackageDefinitionId, int? Version = null);

/// <summary>A quote request: the optional members the applicant selected (never the required ones).</summary>
public sealed record QuotePackageRequest(IReadOnlyList<string>? SelectedOptionalChecks = null);

/// <summary>
/// Copy-on-adopt: the step that turns a global design into a client's configuration.
/// <para>
/// Nothing here edits a copy's JSON. The only mutation is <em>replace</em>: retire the current row and
/// insert a fresh copy of the chosen global version. That keeps the rule from D8 (no client-side
/// editing) enforced by construction rather than by convention, and it means every configuration a
/// client ever ran is still on disk, byte for byte, alongside the history entry that named it.
/// </para>
/// </summary>
public sealed class ClientConfigurationAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;

    public ClientConfigurationAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        ICurrentUser currentUser)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
    }

    public async Task<Result<ClientCaseflowResponse>> AdoptCaseflowAsync(
        Guid clientId,
        AdoptCaseflowRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientCaseflowResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<ClientCaseflowResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before binding a workflow.");
        }

        var definitionId = (request.DefinitionId ?? string.Empty).Trim();

        var definition = await _db.WorkflowDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.DefinitionId == definitionId, cancellationToken);

        if (definition is null)
        {
            return Result<ClientCaseflowResponse>.Fail(ErrorCodes.WorkflowDefinitionNotFound,
                $"Workflow definition '{definitionId}' does not exist.");
        }

        if (definition.CurrentVersion == 0 || definition.Status == DefinitionStatus.Retired)
        {
            return Result<ClientCaseflowResponse>.Fail(ErrorCodes.WorkflowNotAssignable,
                definition.Status == DefinitionStatus.Retired
                    ? $"Workflow definition '{definitionId}' is retired and cannot be adopted."
                    : $"Workflow definition '{definitionId}' has no published version to adopt.");
        }

        var version = request.Version ?? definition.CurrentVersion;

        var source = await _db.WorkflowDefinitionVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.DefinitionId == definitionId && entity.Version == version,
                cancellationToken);

        if (source is null)
        {
            return Result<ClientCaseflowResponse>.Fail(ErrorCodes.WorkflowVersionUnknown,
                $"Workflow definition '{definitionId}' has no version {version}.");
        }

        var active = await _db.ClientCaseflows
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .ToArrayAsync(cancellationToken);

        var current = active.FirstOrDefault();

        if (current is not null
            && current.SourceDefinitionId == definitionId
            && current.SourceVersion == version)
        {
            return Result<ClientCaseflowResponse>.Ok(
                await ProjectCaseflowAsync(current, cancellationToken));
        }

        var now = _clock.UtcNow;
        var previousVersion = current?.SourceVersion ?? 0;

        foreach (var row in active)
        {
            row.Retire(now);
        }

        var adopted = ClientCaseflow.Adopt(
            clientId,
            definitionId,
            version,
            source.WorkflowJson,
            $"{definition.WorkflowName} v{version}",
            _currentUser.SubjectName,
            now);

        _db.ClientCaseflows.Add(adopted);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Caseflow,
            adopted.Id,
            definitionId,
            previousVersion,
            version,
            previousVersion == 0 ? ConfigurationChangeType.Adopted : ConfigurationChangeType.Migrated,
            source.WorkflowJson,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            previousVersion == 0
                ? UserAuditActions.ClientCaseflowAdopted
                : UserAuditActions.ClientCaseflowMigrated,
            AuditEntityTypes.Client,
            clientId,
            previousVersion == 0
                ? $"{client.ClientCode} adopted workflow '{definitionId}' v{version}."
                : $"{client.ClientCode} migrated workflow '{definitionId}' v{previousVersion} -> v{version}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientCaseflowResponse>.Ok(await ProjectCaseflowAsync(adopted, cancellationToken));
    }

    public async Task<Result<ClientCheckResponse>> AdoptCheckAsync(
        Guid clientId,
        AdoptCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientCheckResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<ClientCheckResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before adopting a check.");
        }

        var definition = await _db.CheckDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == request.CheckDefinitionId, cancellationToken);

        if (definition is null)
        {
            return Result<ClientCheckResponse>.Fail(ErrorCodes.CheckDefinitionNotFound,
                $"Check definition {request.CheckDefinitionId} does not exist.");
        }

        if (definition.CurrentVersion == 0 || definition.Status == DefinitionStatus.Retired)
        {
            return Result<ClientCheckResponse>.Fail(ErrorCodes.WorkflowNotAssignable,
                definition.Status == DefinitionStatus.Retired
                    ? $"Check definition '{definition.CheckCode}' is retired and cannot be adopted."
                    : $"Check definition '{definition.CheckCode}' has no published version to adopt.");
        }

        var version = request.Version ?? definition.CurrentVersion;

        var source = await _db.CheckDefinitionVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.CheckDefinitionId == definition.Id && entity.Version == version,
                cancellationToken);

        if (source is null)
        {
            return Result<ClientCheckResponse>.Fail(ErrorCodes.CheckDefinitionVersionUnknown,
                $"Check definition '{definition.CheckCode}' has no version {version}.");
        }

        var existing = await _db.ClientCheckDefinitions
            .Where(row => row.ClientId == clientId
                && row.CheckCode == definition.CheckCode
                && row.Status == ConfigurationStatus.Active)
            .ToArrayAsync(cancellationToken);

        var current = existing.FirstOrDefault();

        if (current is not null && current.SourceVersion == version)
        {
            return Result<ClientCheckResponse>.Ok(await ProjectCheckAsync(current, cancellationToken));
        }

        var now = _clock.UtcNow;
        var previousVersion = current?.SourceVersion ?? 0;

        foreach (var row in existing)
        {
            row.Retire();
        }

        var adopted = ClientCheckDefinition.Adopt(
            clientId,
            definition.Id,
            version,
            definition.CheckCode,
            definition.CheckNameEn,
            source.DefinitionJson,
            _currentUser.SubjectName,
            now,
            definition.CheckNameAr,
            CheckFamily.Normalise(definition.Family ?? CheckFamily.FromCheckCode(definition.CheckCode)));

        _db.ClientCheckDefinitions.Add(adopted);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Check,
            adopted.Id,
            definition.CheckCode,
            previousVersion,
            version,
            previousVersion == 0 ? ConfigurationChangeType.Adopted : ConfigurationChangeType.Migrated,
            source.DefinitionJson,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            previousVersion == 0
                ? UserAuditActions.ClientCheckAdopted
                : UserAuditActions.ClientCheckMigrated,
            AuditEntityTypes.Client,
            clientId,
            previousVersion == 0
                ? $"{client.ClientCode} adopted check '{definition.CheckCode}' v{version}."
                : $"{client.ClientCode} migrated check '{definition.CheckCode}' v{previousVersion} -> v{version}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientCheckResponse>.Ok(await ProjectCheckAsync(adopted, cancellationToken));
    }

    /// <summary>
    /// Copy-on-adopt for a package (D6). The package body is frozen onto the client, and every member
    /// check is adopted at its current published version through the same copy-on-adopt path a single
    /// check takes - so a package adoption is nothing more than "adopt these checks, then bind the unit
    /// that names them". The whole adoption is validated before anything is written: a package whose
    /// checks cannot all be adopted is refused, never half-applied.
    /// </summary>
    public async Task<Result<ClientPackageResponse>> AdoptPackageAsync(
        Guid clientId,
        AdoptPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientPackageResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<ClientPackageResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before adopting a package.");
        }

        var package = await _db.CheckPackages.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == request.PackageDefinitionId, cancellationToken);

        if (package is null)
        {
            return Result<ClientPackageResponse>.Fail(ErrorCodes.PackageDefinitionNotFound,
                $"Check package {request.PackageDefinitionId} does not exist.");
        }

        if (package.CurrentVersion == 0 || package.Status == DefinitionStatus.Retired)
        {
            return Result<ClientPackageResponse>.Fail(ErrorCodes.PackageInvalid,
                package.Status == DefinitionStatus.Retired
                    ? $"Check package '{package.PackageCode}' is retired and cannot be adopted."
                    : $"Check package '{package.PackageCode}' has no published version to adopt.");
        }

        var version = request.Version ?? package.CurrentVersion;

        var source = await _db.CheckPackageVersions.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.PackageDefinitionId == package.Id && entity.Version == version,
                cancellationToken);

        if (source is null)
        {
            return Result<ClientPackageResponse>.Fail(ErrorCodes.PackageVersionUnknown,
                $"Check package '{package.PackageCode}' has no version {version}.");
        }

        var schema = CheckPackageSchema.Parse(source.DefinitionJson);

        if (schema is null)
        {
            return Result<ClientPackageResponse>.Fail(ErrorCodes.PackageInvalid,
                $"The stored body of check package '{package.PackageCode}' v{version} is unreadable.");
        }

        var members = await ResolveMembersAsync(schema, cancellationToken);

        if (members.IsFailure)
        {
            return Result<ClientPackageResponse>.Fail(members.Error!);
        }

        var now = _clock.UtcNow;

        var activePackages = await _db.ClientCheckPackages
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .ToArrayAsync(cancellationToken);

        var current = activePackages.FirstOrDefault();
        var previousVersion = current?.SourceVersion ?? 0;

        foreach (var row in activePackages)
        {
            row.Retire();
        }

        var adopted = ClientCheckPackage.Adopt(
            clientId,
            package.Id,
            version,
            package.PackageCode,
            package.PackageNameEn,
            source.DefinitionJson,
            source.Price,
            source.Currency,
            _currentUser.SubjectName,
            now,
            package.PackageNameAr);

        _db.ClientCheckPackages.Add(adopted);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Package,
            adopted.Id,
            package.PackageCode,
            previousVersion,
            version,
            previousVersion == 0 ? ConfigurationChangeType.Adopted : ConfigurationChangeType.Migrated,
            source.DefinitionJson,
            now,
            _currentUser.SubjectName));

        await AdoptMemberChecksAsync(clientId, members.Value, now, cancellationToken);

        _audit.Record(
            previousVersion == 0
                ? UserAuditActions.ClientPackageAdopted
                : UserAuditActions.ClientPackageMigrated,
            AuditEntityTypes.Client,
            clientId,
            previousVersion == 0
                ? $"{client.ClientCode} adopted package '{package.PackageCode}' v{version} " +
                  $"({schema.Checks.Count} checks, {source.Price} {source.Currency})."
                : $"{client.ClientCode} migrated package '{package.PackageCode}' " +
                  $"v{previousVersion} -> v{version}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPackageResponse>.Ok(
            await ProjectPackageAsync(adopted, cancellationToken));
    }

    /// <summary>Retires a client's check without deleting it: past submissions must stay explainable.</summary>
    public async Task<Result> RetireCheckAsync(
        Guid clientId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var row = await _db.ClientCheckDefinitions
            .FirstOrDefaultAsync(entity => entity.ClientId == clientId
                && entity.CheckCode == checkCode
                && entity.Status == ConfigurationStatus.Active, cancellationToken);

        if (row is null)
        {
            return Result.Fail(ErrorCodes.CheckNotConfigured,
                $"Client {clientId} has no active check '{checkCode}'.");
        }

        row.Retire();

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Check,
            row.Id,
            row.CheckCode,
            row.SourceVersion,
            0,
            ConfigurationChangeType.Retired,
            row.DefinitionJson,
            _clock.UtcNow,
            _currentUser.SubjectName));

        _audit.Record(UserAuditActions.ClientCheckRetired, AuditEntityTypes.Client, clientId,
            $"Check '{checkCode}' retired for client {clientId}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }

    /// <summary>One package member resolved against the catalogue: the check it names and its terms.</summary>
    private sealed record PackageMemberTarget(string CheckCode, bool IsOptional, decimal? UnitCost);

    /// <summary>
    /// Proves - before a single row is written - that every member of the package can be adopted: the
    /// check exists, it has a published version and it is still offered.
    /// </summary>
    private async Task<Result<PackageMemberTarget[]>> ResolveMembersAsync(
        CheckPackageSchema schema,
        CancellationToken cancellationToken)
    {
        var codes = schema.AllCheckCodes;

        var definitions = await _db.CheckDefinitions.AsNoTracking()
            .Where(check => codes.Contains(check.CheckCodeNormalized))
            .ToArrayAsync(cancellationToken);

        var targets = new List<PackageMemberTarget>(schema.Checks.Count);

        foreach (var member in schema.Checks)
        {
            var definition = definitions.FirstOrDefault(check =>
                string.Equals(check.CheckCode, member.CheckCode, StringComparison.OrdinalIgnoreCase));

            if (definition is null)
            {
                return Result<PackageMemberTarget[]>.Fail(ErrorCodes.PackageInvalid,
                    $"The package names check '{member.CheckCode}', which the catalogue does not have.");
            }

            if (definition.CurrentVersion == 0 || definition.Status == DefinitionStatus.Retired)
            {
                return Result<PackageMemberTarget[]>.Fail(ErrorCodes.CheckNotPublished,
                    $"The package names check '{definition.CheckCode}', which has no published version or is retired.");
            }

            targets.Add(new PackageMemberTarget(definition.CheckCode, member.IsOptional, member.UnitCost));
        }

        return Result<PackageMemberTarget[]>.Ok(targets.ToArray());
    }

    /// <summary>
    /// Adopts each member check at its current published version, through the same replace-don't-edit rule
    /// a single check adoption uses. A member the client already runs at the same version is left alone.
    /// </summary>
    private async Task AdoptMemberChecksAsync(
        Guid clientId,
        IReadOnlyList<PackageMemberTarget> members,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var codes = members.Select(member => member.CheckCode).ToArray();

        var definitions = await _db.CheckDefinitions
            .Where(check => codes.Contains(check.CheckCodeNormalized))
            .ToArrayAsync(cancellationToken);

        var definitionIds = definitions.Select(definition => definition.Id).ToArray();

        var versions = await _db.CheckDefinitionVersions.AsNoTracking()
            .Where(version => definitionIds.Contains(version.CheckDefinitionId))
            .ToArrayAsync(cancellationToken);

        var existing = await _db.ClientCheckDefinitions
            .Where(row => row.ClientId == clientId
                && codes.Contains(row.CheckCode)
                && row.Status == ConfigurationStatus.Active)
            .ToArrayAsync(cancellationToken);

        foreach (var member in members)
        {
            var definition = definitions.FirstOrDefault(check =>
                string.Equals(check.CheckCode, member.CheckCode, StringComparison.OrdinalIgnoreCase));

            if (definition is null)
            {
                continue;
            }

            var source = versions.FirstOrDefault(version =>
                version.CheckDefinitionId == definition.Id && version.Version == definition.CurrentVersion);

            if (source is null)
            {
                continue;
            }

            var current = existing.FirstOrDefault(row =>
                string.Equals(row.CheckCode, definition.CheckCode, StringComparison.OrdinalIgnoreCase));

            if (current is not null && current.SourceVersion == definition.CurrentVersion)
            {
                continue;
            }

            var previousVersion = current?.SourceVersion ?? 0;

            foreach (var row in existing.Where(row =>
                string.Equals(row.CheckCode, definition.CheckCode, StringComparison.OrdinalIgnoreCase)))
            {
                row.Retire();
            }

            var copy = ClientCheckDefinition.Adopt(
                clientId,
                definition.Id,
                definition.CurrentVersion,
                definition.CheckCode,
                definition.CheckNameEn,
                source.DefinitionJson,
                _currentUser.SubjectName,
                now,
                definition.CheckNameAr,
                CheckFamily.Normalise(definition.Family ?? CheckFamily.FromCheckCode(definition.CheckCode)));

            _db.ClientCheckDefinitions.Add(copy);

            _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
                clientId,
                ConfigurationTypes.Check,
                copy.Id,
                definition.CheckCode,
                previousVersion,
                definition.CurrentVersion,
                previousVersion == 0 ? ConfigurationChangeType.Adopted : ConfigurationChangeType.Migrated,
                source.DefinitionJson,
                now,
                _currentUser.SubjectName));

            _audit.Record(
                previousVersion == 0
                    ? UserAuditActions.ClientCheckAdopted
                    : UserAuditActions.ClientCheckMigrated,
                AuditEntityTypes.Client,
                clientId,
                previousVersion == 0
                    ? $"Check '{definition.CheckCode}' adopted for client {clientId} through a package."
                    : $"Check '{definition.CheckCode}' migrated v{previousVersion} -> " +
                      $"v{definition.CurrentVersion} for client {clientId} through a package.");
        }
    }

    private async Task<ClientCaseflowResponse> ProjectCaseflowAsync(
        ClientCaseflow row,
        CancellationToken cancellationToken)
    {
        var latest = await _db.WorkflowDefinitions.AsNoTracking()
            .Where(definition => definition.DefinitionId == row.SourceDefinitionId)
            .Select(definition => definition.CurrentVersion)
            .FirstOrDefaultAsync(cancellationToken);

        return new ClientCaseflowResponse(
            row.Id,
            row.SourceDefinitionId,
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Description,
            row.Status.ToString(),
            row.EffectiveFrom,
            row.CreatedBy,
            row.WorkflowJson);
    }

    private async Task<ClientCheckResponse> ProjectCheckAsync(
        ClientCheckDefinition row,
        CancellationToken cancellationToken)
    {
        var latest = await _db.CheckDefinitions.AsNoTracking()
            .Where(definition => definition.Id == row.SourceCheckDefinitionId)
            .Select(definition => definition.CurrentVersion)
            .FirstOrDefaultAsync(cancellationToken);

        return new ClientCheckResponse(
            row.Id,
            row.CheckCode,
            row.CheckNameEn,
            row.CheckNameAr,
            string.IsNullOrWhiteSpace(row.Family) ? CheckFamily.FromCheckCode(row.CheckCode) : row.Family,
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Status.ToString(),
            row.DefinitionJson,
            row.CreatedAt);
    }

    /// <summary>
    /// A quote for the client's active package: the package price plus the unit cost of every optional
    /// member the applicant selected (D4). Required members are always included and never priced again.
    /// </summary>
    public async Task<Result<PackageQuoteResponse>> QuoteAsync(
        Guid clientId,
        QuotePackageRequest request,
        CancellationToken cancellationToken = default)
    {
        var copy = await _db.ClientCheckPackages.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientId == clientId
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        if (copy is null)
        {
            return Result<PackageQuoteResponse>.Fail(ErrorCodes.PackageNotConfigured,
                $"Client {clientId} has not adopted a package.");
        }

        var schema = CheckPackageSchema.Parse(copy.DefinitionJson);

        if (schema is null)
        {
            return Result<PackageQuoteResponse>.Fail(ErrorCodes.PackageInvalid,
                $"The stored body of package '{copy.PackageCode}' is unreadable.");
        }

        var selected = (request.SelectedOptionalChecks ?? [])
            .Select(code => CoreCheckDefinition.Normalize(code))
            .ToArray();

        var families = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .Select(row => new { row.CheckCode, row.Family })
            .ToArrayAsync(cancellationToken);

        var lines = schema.Checks.Select(member =>
        {
            var copyOfCheck = families.FirstOrDefault(
                row => string.Equals(row.CheckCode, member.CheckCode, StringComparison.OrdinalIgnoreCase));

            var family = string.IsNullOrWhiteSpace(copyOfCheck?.Family)
                ? CheckFamily.FromCheckCode(member.CheckCode)
                : copyOfCheck!.Family;

            return new PackageQuoteLine(
                member.CheckCode,
                family,
                member.IsOptional,
                member.UnitCost,
                Selected: !member.IsOptional
                    || selected.Contains(member.CheckCode, StringComparer.OrdinalIgnoreCase));
        }).ToArray();

        return Result<PackageQuoteResponse>.Ok(new PackageQuoteResponse(
            copy.PackageCode,
            copy.SourceVersion,
            copy.Price,
            copy.Currency,
            lines,
            schema.Quote(selected)));
    }

    /// <summary>Retires the client's package copy. The checks it adopted stay; they are separate rows.</summary>
    public async Task<Result> RetirePackageAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var row = await _db.ClientCheckPackages
            .FirstOrDefaultAsync(entity => entity.ClientId == clientId
                && entity.Status == ConfigurationStatus.Active, cancellationToken);

        if (row is null)
        {
            return Result.Fail(ErrorCodes.PackageNotConfigured,
                $"Client {clientId} has no active package.");
        }

        row.Retire();

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            clientId,
            ConfigurationTypes.Package,
            row.Id,
            row.PackageCode,
            row.SourceVersion,
            0,
            ConfigurationChangeType.Retired,
            row.DefinitionJson,
            _clock.UtcNow,
            _currentUser.SubjectName));

        _audit.Record(UserAuditActions.ClientPackageRetired, AuditEntityTypes.Client, clientId,
            $"Package '{row.PackageCode}' retired for client {clientId}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }

    private async Task<ClientPackageResponse> ProjectPackageAsync(
        ClientCheckPackage row,
        CancellationToken cancellationToken)
    {
        var latest = await _db.CheckPackages.AsNoTracking()
            .Where(package => package.Id == row.SourcePackageDefinitionId)
            .Select(package => package.CurrentVersion)
            .FirstOrDefaultAsync(cancellationToken);

        var schema = CheckPackageSchema.Parse(row.DefinitionJson);

        return new ClientPackageResponse(
            row.Id,
            row.PackageCode,
            row.PackageNameEn,
            row.PackageNameAr,
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Price,
            row.Currency,
            row.Status.ToString(),
            schema is null
                ? []
                : schema.Checks
                    .Select(member => new CheckPackageMemberResponse(
                        member.CheckCode, member.IsOptional, member.UnitCost))
                    .ToArray(),
            row.DefinitionJson,
            row.CreatedAt);
    }
}
