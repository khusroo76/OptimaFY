using System.Text.Json;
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
/// The personal-data fields pinned to a case (decision 12). They hang off the client, not off a check:
/// a check may be optional or retired, but the applicant's identity and contact details have to exist
/// before a case can be worked at all.
/// <para>
/// Fields are versioned rather than edited in place. Every write freezes the body into
/// <see cref="ClientPersonalDataFieldVersion"/>, so a case that captured v2 can still be explained after
/// the field was revised to v3 and retired.
/// </para>
/// </summary>
public sealed partial class ClientPersonalDataAdmin
{
    private static readonly JsonSerializerOptions SnapshotOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly ClientAuditLog _audit;

    public ClientPersonalDataAdmin(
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

    public async Task<Result<IReadOnlyList<ClientPersonalDataFieldResponse>>> ListAsync(
        Guid clientId,
        bool includeRetired,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Clients.AnyAsync(client => client.Id == clientId, cancellationToken))
        {
            return Result<IReadOnlyList<ClientPersonalDataFieldResponse>>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var fields = _db.ClientPersonalDataFields.AsNoTracking().Where(field => field.ClientId == clientId);

        if (!includeRetired)
        {
            fields = fields.Where(field => field.Status == ConfigurationStatus.Active);
        }

        var rows = await fields
            .OrderBy(field => field.DisplayOrder)
            .ThenBy(field => field.FieldCode)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<ClientPersonalDataFieldResponse>>.Ok(rows.Select(Project).ToArray());
    }

    private static string Fingerprint(string snapshotJson) => WorkflowDefinitionRules.Fingerprint(snapshotJson);

    private static string Snapshot(ClientPersonalDataField field) => JsonSerializer.Serialize(new
    {
        fieldCode = field.FieldCode,
        labelEn = field.LabelEn,
        labelAr = field.LabelAr,
        fieldType = field.FieldType.ToString(),
        isRequired = field.IsRequired,
        displayOrder = field.DisplayOrder,
        version = field.Version,
    }, SnapshotOptions);

    private static PersonalDataFieldType? ParseType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return PersonalDataFieldType.Text;
        }

        return Enum.TryParse<PersonalDataFieldType>(value.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : (PersonalDataFieldType?)null;
    }

    private static ClientPersonalDataFieldResponse Project(ClientPersonalDataField field) => new(
        field.Id,
        field.FieldCode,
        field.LabelEn,
        field.LabelAr,
        field.FieldType.ToString(),
        field.IsRequired,
        field.Version,
        field.DisplayOrder,
        field.Status.ToString(),
        field.CreatedAt,
        field.UpdatedAt);
}
