namespace OptimaFY.OptimumCore.Domain;

/// <summary>The shape of a personal-data value, so the case screen can render the right control.</summary>
public enum PersonalDataFieldType
{
    Text = 1,
    Number = 2,
    Date = 3,
    Boolean = 4,
    Email = 5,
    Phone = 6,
}

/// <summary>
/// A field of applicant personal data that every case for this client must carry (decision 12). It is
/// pinned to the <em>case</em>, not to a check: a check can be optional or retired, but the applicant's
/// name, identity number and contact details have to exist before a case can be worked at all.
/// <para>
/// Fields are versioned rather than edited: what a case captured is what the field said when the case
/// started, and a later rename or retirement cannot rewrite it.
/// </para>
/// </summary>
public sealed class ClientPersonalDataField
{
    public const int MaxFieldCodeLength = 50;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>Client-scoped, upper snake case, e.g. <c>APPLICANT_ID_NUMBER</c>.</summary>
    public string FieldCode { get; private set; } = string.Empty;

    public string FieldCodeNormalized { get; private set; } = string.Empty;

    public string LabelEn { get; private set; } = string.Empty;

    public string? LabelAr { get; private set; }

    public PersonalDataFieldType FieldType { get; private set; } = PersonalDataFieldType.Text;

    /// <summary>When true the case cannot be submitted without a value for this field.</summary>
    public bool IsRequired { get; private set; } = true;

    /// <summary>Field-level version, incremented on every edit. The case pins it.</summary>
    public int Version { get; private set; } = 1;

    public int DisplayOrder { get; private set; }

    public ConfigurationStatus Status { get; private set; } = ConfigurationStatus.Active;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ClientPersonalDataField Create(
        Guid clientId,
        string fieldCode,
        string labelEn,
        DateTimeOffset now,
        string createdBy,
        PersonalDataFieldType fieldType = PersonalDataFieldType.Text,
        bool isRequired = true,
        string? labelAr = null,
        int displayOrder = 0) => new()
    {
        ClientId = clientId,
        FieldCode = Conform(fieldCode),
        FieldCodeNormalized = Normalize(fieldCode),
        LabelEn = LookupText.Require(labelEn, 200, "A field label is required."),
        LabelAr = LookupText.Optional(labelAr, 200),
        FieldType = fieldType,
        IsRequired = isRequired,
        Version = 1,
        DisplayOrder = displayOrder,
        Status = ConfigurationStatus.Active,
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    /// <summary>An edit is a new version: the row keeps its identity, the case pins <see cref="Version"/>.</summary>
    public void Revise(
        string labelEn,
        DateTimeOffset now,
        PersonalDataFieldType? fieldType = null,
        bool? isRequired = null,
        string? labelAr = null,
        int? displayOrder = null)
    {
        LabelEn = LookupText.Require(labelEn, 200, "A field label is required.");
        LabelAr = LookupText.Optional(labelAr, 200);
        FieldType = fieldType ?? FieldType;
        IsRequired = isRequired ?? IsRequired;
        DisplayOrder = displayOrder ?? DisplayOrder;
        Version++;
        UpdatedAt = now;
    }

    public void Retire(DateTimeOffset now)
    {
        Status = ConfigurationStatus.Retired;
        UpdatedAt = now;
    }

    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsValidCode(string? code)
    {
        var value = Normalize(code);

        return value.Length is > 0 and <= MaxFieldCodeLength
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
    }

    private static string Conform(string code) => IsValidCode(code)
        ? Normalize(code)
        : throw new ArgumentException(
            $"A field code is 1-{MaxFieldCodeLength} letters, digits, dashes or underscores.", nameof(code));
}

/// <summary>
/// The frozen body of one version of a <see cref="ClientPersonalDataField"/>. A case that pinned v2 can be
/// explained after the field was revised to v3, and after it was retired.
/// </summary>
public sealed class ClientPersonalDataFieldVersion
{
    public Guid ClientPersonalDataFieldId { get; private set; }

    public int Version { get; private set; }

    public string SnapshotJson { get; private set; } = string.Empty;

    public string Fingerprint { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public static ClientPersonalDataFieldVersion Capture(
        Guid fieldId,
        int version,
        string snapshotJson,
        string fingerprint,
        DateTimeOffset now,
        string recordedBy) => new()
    {
        ClientPersonalDataFieldId = fieldId,
        Version = version,
        SnapshotJson = snapshotJson,
        Fingerprint = fingerprint,
        RecordedAt = now,
        RecordedBy = string.IsNullOrWhiteSpace(recordedBy) ? "system" : recordedBy,
    };
}
