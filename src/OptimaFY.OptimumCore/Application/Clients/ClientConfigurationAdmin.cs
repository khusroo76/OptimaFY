using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>Omit <c>Version</c> to take the newest published one.</summary>
public sealed record AdoptCaseflowRequest(string? DefinitionId, int? Version = null);

public sealed record AdoptCheckRequest(Guid CheckDefinitionId, int? Version = null);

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

        if (definition.CurrentVersion == 0)
        {
            return Result<ClientCaseflowResponse>.Fail(ErrorCodes.WorkflowNotAssignable,
                $"Workflow definition '{definitionId}' has no published version to adopt.");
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

        if (definition.CurrentVersion == 0)
        {
            return Result<ClientCheckResponse>.Fail(ErrorCodes.WorkflowNotAssignable,
                $"Check definition '{definition.CheckCode}' has no published version to adopt.");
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
            definition.CheckNameAr);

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
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Status.ToString(),
            row.DefinitionJson,
            row.CreatedAt);
    }
}
