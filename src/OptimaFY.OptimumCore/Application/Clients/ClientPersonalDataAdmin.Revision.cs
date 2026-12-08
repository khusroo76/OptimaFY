using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>Revising and retiring a personal-data field, one frozen version at a time.</summary>
public sealed partial class ClientPersonalDataAdmin
{
    /// <summary>
    /// Edits a field. The edit is a new version and the previous body is frozen first, so a case that
    /// captured it keeps its own copy of what it asked for.
    /// </summary>
    public async Task<Result<ClientPersonalDataFieldResponse>> UpdateAsync(
        Guid clientId,
        Guid fieldId,
        UpdatePersonalDataFieldRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before editing a field.");
        }

        var field = await _db.ClientPersonalDataFields
            .FirstOrDefaultAsync(row => row.Id == fieldId
                && row.ClientId == clientId
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        if (field is null)
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(ErrorCodes.PersonalDataFieldNotFound,
                $"Client {clientId} has no active personal-data field {fieldId}.");
        }

        PersonalDataFieldType? fieldType = null;

        if (!string.IsNullOrWhiteSpace(request.FieldType))
        {
            fieldType = ParseType(request.FieldType);

            if (fieldType is null)
            {
                return Result<ClientPersonalDataFieldResponse>.Fail(ErrorCodes.PersonalDataFieldInvalid,
                    $"'{request.FieldType}' is not a known field type.");
            }
        }

        var now = _clock.UtcNow;

        field.Revise(
            string.IsNullOrWhiteSpace(request.LabelEn) ? field.LabelEn : request.LabelEn,
            now,
            fieldType,
            request.IsRequired,
            request.LabelAr ?? field.LabelAr,
            request.DisplayOrder);

        var snapshot = Snapshot(field);

        _db.ClientPersonalDataFieldVersions.Add(ClientPersonalDataFieldVersion.Capture(
            field.Id, field.Version, snapshot, Fingerprint(snapshot), now, _currentUser.SubjectName));

        var version = client.BumpConfiguration(now);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            client.Id,
            ConfigurationTypes.PersonalData,
            field.Id,
            field.FieldCode,
            field.Version - 1,
            field.Version,
            ConfigurationChangeType.Migrated,
            snapshot,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            client.Id,
            ClientAuditActions.PersonalDataUpdated,
            ClientAuditEntityTypes.PersonalData,
            $"{client.ClientCode} revised personal-data field '{field.FieldCode}' to v{field.Version}.",
            version,
            entityId: field.Id.ToString(),
            entityLabel: field.FieldCode,
            detailJson: snapshot);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPersonalDataFieldResponse>.Ok(Project(field));
    }

    /// <summary>
    /// Retires a field. It is never deleted: the version rows it froze are what explain a case that
    /// captured it, and the code stays taken so a later field cannot inherit its meaning.
    /// </summary>
    public async Task<Result> RetireAsync(
        Guid clientId,
        Guid fieldId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result.Fail(ErrorCodes.ClientNotFound, $"Client {clientId} does not exist.");
        }

        var field = await _db.ClientPersonalDataFields
            .FirstOrDefaultAsync(row => row.Id == fieldId
                && row.ClientId == clientId
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        if (field is null)
        {
            return Result.Fail(ErrorCodes.PersonalDataFieldNotFound,
                $"Client {clientId} has no active personal-data field {fieldId}.");
        }

        var now = _clock.UtcNow;
        var snapshot = Snapshot(field);

        field.Retire(now);

        var version = client.BumpConfiguration(now);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            client.Id,
            ConfigurationTypes.PersonalData,
            field.Id,
            field.FieldCode,
            field.Version,
            toVersion: 0,
            ConfigurationChangeType.Retired,
            snapshot,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            client.Id,
            ClientAuditActions.PersonalDataRetired,
            ClientAuditEntityTypes.PersonalData,
            $"{client.ClientCode} retired personal-data field '{field.FieldCode}' (v{field.Version}).",
            version,
            entityId: field.Id.ToString(),
            entityLabel: field.FieldCode,
            detailJson: snapshot);

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }
}
