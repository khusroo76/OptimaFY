using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;


namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The write half of the personal-data field service.</summary>
public sealed partial class ClientPersonalDataAdmin
{
    /// <summary>
    /// Adds a field. The code is immutable and unique inside the client for good - including after the
    /// field is retired - because a case that stored a value under it must never point at a different field.
    /// </summary>
    public async Task<Result<ClientPersonalDataFieldResponse>> AddAsync(
        Guid clientId,
        AddPersonalDataFieldRequest request,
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
                $"Client '{client.ClientCode}' is deactivated; reactivate it before adding a field.");
        }

        if (!ClientPersonalDataField.IsValidCode(request.FieldCode))
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(AppError.Validation(
                nameof(request.FieldCode),
                $"A field code is 1-{ClientPersonalDataField.MaxFieldCodeLength} letters, digits, dashes " +
                "or underscores."));
        }

        if (string.IsNullOrWhiteSpace(request.LabelEn))
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(AppError.Validation(
                nameof(request.LabelEn), "A field label is required."));
        }

        var fieldType = ParseType(request.FieldType);

        if (fieldType is null)
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(ErrorCodes.PersonalDataFieldInvalid,
                $"'{request.FieldType}' is not a known field type.");
        }

        var code = ClientPersonalDataField.Normalize(request.FieldCode);

        if (await _db.ClientPersonalDataFields.AnyAsync(field => field.ClientId == clientId
            && field.FieldCodeNormalized == code, cancellationToken))
        {
            return Result<ClientPersonalDataFieldResponse>.Fail(ErrorCodes.PersonalDataFieldExists,
                $"Client '{client.ClientCode}' already has a field '{code}'.");
        }

        var now = _clock.UtcNow;

        var created = ClientPersonalDataField.Create(
            clientId,
            code,
            request.LabelEn,
            now,
            _currentUser.SubjectName,
            fieldType.Value,
            request.IsRequired,
            request.LabelAr,
            request.DisplayOrder ?? 0);

        _db.ClientPersonalDataFields.Add(created);

        var snapshot = Snapshot(created);

        _db.ClientPersonalDataFieldVersions.Add(ClientPersonalDataFieldVersion.Capture(
            created.Id, created.Version, snapshot, Fingerprint(snapshot), now, _currentUser.SubjectName));

        var version = client.BumpConfiguration(now);

        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            client.Id,
            ConfigurationTypes.PersonalData,
            created.Id,
            created.FieldCode,
            fromVersion: 0,
            toVersion: created.Version,
            ConfigurationChangeType.Adopted,
            snapshot,
            now,
            _currentUser.SubjectName));

        _audit.Record(
            client.Id,
            ClientAuditActions.PersonalDataAdded,
            ClientAuditEntityTypes.PersonalData,
            $"{client.ClientCode} added personal-data field '{created.FieldCode}' " +
            $"({created.FieldType}, {(created.IsRequired ? "required" : "optional")}).",
            version,
            entityId: created.Id.ToString(),
            entityLabel: created.FieldCode,
            detailJson: snapshot);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPersonalDataFieldResponse>.Ok(Project(created));
    }
}
