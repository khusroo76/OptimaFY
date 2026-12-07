namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A check a client has adopted: a frozen copy of one published global check definition version,
/// keyed per client by <see cref="CheckCode"/>. A client can only be validated against checks it has
/// adopted, which is what makes the client-nested check data route safe.
/// </summary>
public sealed class ClientCheckDefinition
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    public Guid SourceCheckDefinitionId { get; private set; }

    public int SourceVersion { get; private set; }

    /// <summary>Unique per client; the caller submits this code and never a GUID.</summary>
    public string CheckCode { get; private set; } = string.Empty;

    public string CheckNameEn { get; private set; } = string.Empty;

    public string? CheckNameAr { get; private set; }

    /// <summary>The family frozen with the copy; the case snapshot groups on this, never on a code prefix.</summary>
    public string Family { get; private set; } = string.Empty;

    /// <summary>The frozen schema copy the validator reads. Never re-read from the global table.</summary>
    public string DefinitionJson { get; private set; } = string.Empty;

    public ConfigurationStatus Status { get; private set; } = ConfigurationStatus.Active;

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ClientCheckDefinition Adopt(
        Guid clientId,
        Guid sourceCheckDefinitionId,
        int sourceVersion,
        string checkCode,
        string checkNameEn,
        string definitionJson,
        string createdBy,
        DateTimeOffset now,
        string? checkNameAr = null,
        string? family = null) => new()
    {
        ClientId = clientId,
        SourceCheckDefinitionId = sourceCheckDefinitionId,
        SourceVersion = sourceVersion,
        CheckCode = (checkCode ?? string.Empty).Trim(),
        CheckNameEn = (checkNameEn ?? string.Empty).Trim(),
        CheckNameAr = string.IsNullOrWhiteSpace(checkNameAr) ? null : checkNameAr.Trim(),
        Family = (family ?? string.Empty).Trim(),
        DefinitionJson = definitionJson,
        Status = ConfigurationStatus.Active,
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    public void Retire() => Status = ConfigurationStatus.Retired;
}

/// <summary>
/// Append-only record of every configuration move a client made, with the JSON that was in force.
/// The client's current row answers "what does it run"; this table answers "what did it run, when,
/// and who changed it" - which is what an audit asks.
/// </summary>
public sealed class ClientConfigurationHistory
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary><see cref="ConfigurationTypes.Caseflow"/> or <see cref="ConfigurationTypes.Check"/>.</summary>
    public string ConfigurationType { get; private set; } = string.Empty;

    /// <summary>The client row this entry describes (a <see cref="ClientCaseflow"/> or a copy id).</summary>
    public Guid ConfigurationReferenceId { get; private set; }

    /// <summary>Human readable key: the definition id for a case flow, the check code for a check.</summary>
    public string ReferenceCode { get; private set; } = string.Empty;

    public int FromVersion { get; private set; }

    public int ToVersion { get; private set; }

    public ConfigurationChangeType ChangeType { get; private set; }

    /// <summary>The JSON that became effective. Lets the timeline be replayed without the copies.</summary>
    public string SnapshotJson { get; private set; } = string.Empty;

    public DateTimeOffset ChangedAt { get; private set; }

    public string ChangedBy { get; private set; } = string.Empty;

    public static ClientConfigurationHistory Record(
        Guid clientId,
        string configurationType,
        Guid configurationReferenceId,
        string referenceCode,
        int fromVersion,
        int toVersion,
        ConfigurationChangeType changeType,
        string snapshotJson,
        DateTimeOffset changedAt,
        string changedBy) => new()
    {
        ClientId = clientId,
        ConfigurationType = configurationType,
        ConfigurationReferenceId = configurationReferenceId,
        ReferenceCode = referenceCode,
        FromVersion = fromVersion,
        ToVersion = toVersion,
        ChangeType = changeType,
        SnapshotJson = snapshotJson,
        ChangedAt = changedAt,
        ChangedBy = string.IsNullOrWhiteSpace(changedBy) ? "system" : changedBy,
    };
}

/// <summary>Values of <see cref="ClientConfigurationHistory.ConfigurationType"/>; clients branch on these.</summary>
public static class ConfigurationTypes
{
    public const string Caseflow = "caseflow";
    public const string Check = "check";
    public const string Client = "client";
    public const string Package = "package";
}
