namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// What kind of row is holding a reference-data value. It is the answer to "why can this row not be deleted?":
/// a price quotes a currency, a case pins a client country, a staff roster carries a gender. The values are
/// stable strings, because they are stored on the usage rows and read back by the admin screen.
/// </summary>
public static class ReferenceDataUsedBy
{
    public const string Client = "client";
    public const string ClientPrice = "client-price";
    public const string ClientCheck = "client-check";
    public const string PersonalDataField = "personal-data-field";
    public const string Package = "package";
    public const string Staff = "staff";
}

/// <summary>
/// One set of reference data the administrator maintains. <c>IsTyped</c> marks a set whose rows live in a
/// master table of their own (countries, currencies) instead of the generic item table: those carry
/// invariants of their own - an ISO shape, a decimal precision - and the generic table cannot police them.
/// </summary>
public sealed record ReferenceDataSet(
    string Code,
    string NameEn,
    string? NameAr,
    string Description,
    bool IsTyped,
    bool IsSystem,
    bool AllowsDelete);

/// <summary>
/// The sets the platform offers, as a closed registry: a route takes a set key from this list, so an unknown
/// key is answered with <c>lookup_set_unknown</c> instead of creating a table nobody asked for. Document types,
/// genders, marital statuses and languages are seeded on start-up and maintained by the administrator - they
/// are data here, because a market can need another document the day it joins.
/// <para>
/// Check families are deliberately absent: a family is a reporting bucket the check catalogue code owns.
/// </para>
/// </summary>
public static class ReferenceDataSets
{
    public const string Countries = "countries";
    public const string Currencies = "currencies";
    public const string DocumentTypes = "document-types";
    public const string IdentityDocumentTypes = "identity-document-types";
    public const string Genders = "genders";
    public const string MaritalStatuses = "marital-statuses";
    public const string Languages = "languages";

    public static readonly ReferenceDataSet[] All =
    [
        new(Countries, "Countries", "الدول",
            "ISO 3166-1 alpha-2 country master, with the international dialling code.",
            IsTyped: true, IsSystem: true, AllowsDelete: false),
        new(Currencies, "Currencies", "العملات",
            "ISO 4217 currency master, with the decimal places its amounts are rendered at.",
            IsTyped: true, IsSystem: true, AllowsDelete: false),
        new(DocumentTypes, "Document types", "أنواع المستندات",
            "What a case document may be. A type carries the MIME list and the size cap intake enforces.",
            IsTyped: false, IsSystem: true, AllowsDelete: true),
        new(IdentityDocumentTypes, "Identity document types", "أنواع إثبات الهوية",
            "What an applicant may register and upload as proof of identity (passport, national ID, residence permit).",
            IsTyped: false, IsSystem: true, AllowsDelete: true),
        new(Genders, "Genders", "الجنس",
            "The gender vocabulary a personal-data field or a staff record picks from.",
            IsTyped: false, IsSystem: true, AllowsDelete: true),
        new(MaritalStatuses, "Marital statuses", "الحالة الاجتماعية",
            "The marital-status vocabulary the personal-data fields pick from.",
            IsTyped: false, IsSystem: true, AllowsDelete: true),
        new(Languages, "Languages", "اللغات",
            "ISO 639-1 language master, used by correspondence and by the client preferences.",
            IsTyped: false, IsSystem: true, AllowsDelete: true),
    ];

    /// <summary>Resolves a set key, case-insensitively; null when the platform does not own it.</summary>
    public static ReferenceDataSet? Find(string? code)
    {
        var normalized = Normalize(code);

        foreach (var set in All)
        {
            if (set.Code == normalized)
            {
                return set;
            }
        }

        return null;
    }

    /// <summary>Set keys are lower case and dashed; a caller may pass any case.</summary>
    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant();
}

/// <summary>
/// One row of a generic reference-data set: a document type, a gender, a marital status, a language. The row is
/// addressed by its set and its code, never by its id, because a caller stores the pair (a personal-data field
/// pins <c>document-types:PASSPORT</c>, not a GUID that a reseed could move).
/// <para>
/// Rows are deactivated rather than deleted once anything points at them - see <see cref="ReferenceDataUsage"/>,
/// which is what makes "delete" a question the service can answer instead of a guess.
/// </para>
/// </summary>
public sealed class ReferenceDataItem
{
    public const int MaxCodeLength = 50;
    public const int MaxLabelLength = 200;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Which set the row belongs to, e.g. <c>document-types</c>. Half of the business key.</summary>
    public string SetCode { get; private set; } = string.Empty;

    /// <summary>The code a caller stores and submits: upper case, unique inside its set.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>Case-folded copy of <see cref="Code"/>; every lookup goes through this column.</summary>
    public string CodeNormalized { get; private set; } = string.Empty;

    public string LabelEn { get; private set; } = string.Empty;

    public string? LabelAr { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Picker order inside the set; ties fall back to the label.</summary>
    public int DisplayOrder { get; private set; }

    /// <summary>Free-form JSON for a set-specific detail (a document type MIME list, a flag). Optional.</summary>
    public string? AttributesJson { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>True for a row the platform seeded, false for one an administrator added.</summary>
    public bool IsSeeded { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ReferenceDataItem Create(
        string setCode,
        string code,
        string labelEn,
        DateTimeOffset now,
        string? labelAr = null,
        string? description = null,
        int displayOrder = 0,
        string? attributesJson = null,
        bool isSeeded = false,
        string? createdBy = null) => new()
    {
        SetCode = ReferenceDataSets.Normalize(setCode),
        Code = ConformCode(code),
        CodeNormalized = NormalizeCode(code),
        LabelEn = RequireText(labelEn, MaxLabelLength, "A label is required."),
        LabelAr = OptionalText(labelAr, MaxLabelLength),
        Description = OptionalText(description, 500),
        DisplayOrder = displayOrder,
        AttributesJson = Blank(attributesJson),
        IsActive = true,
        IsSeeded = isSeeded,
        CreatedAt = now,
        CreatedBy = Blank(createdBy) ?? "system",
    };

    /// <summary>An omitted member keeps its value, so a partial edit never blanks a field by accident.</summary>
    public void Describe(
        DateTimeOffset now,
        string? labelEn = null,
        string? labelAr = null,
        string? description = null,
        int? displayOrder = null,
        string? attributesJson = null)
    {
        if (!string.IsNullOrWhiteSpace(labelEn))
        {
            LabelEn = RequireText(labelEn, MaxLabelLength, "A label is required.");
        }

        LabelAr = OptionalText(labelAr, MaxLabelLength) ?? LabelAr;
        Description = OptionalText(description, 500) ?? Description;

        if (displayOrder is not null)
        {
            DisplayOrder = displayOrder.Value;
        }

        AttributesJson = Blank(attributesJson) ?? AttributesJson;
        UpdatedAt = now;
    }

    public void SetActive(bool active, DateTimeOffset now)
    {
        IsActive = active;
        UpdatedAt = now;
    }

    /// <summary>Upper-cased and trimmed: the shape a caller submits and the shape the row stores.</summary>
    public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>
    /// A code starts with a letter and holds letters, digits, dashes or underscores. It is what an author types
    /// into a check body, so it has to survive a URL segment and a form field unchanged.
    /// </summary>
    public static bool IsValidCode(string? code)
    {
        var value = NormalizeCode(code);

        return value.Length is > 0 and <= MaxCodeLength
            && char.IsAsciiLetter(value[0])
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
    }

    private static string ConformCode(string? code) => IsValidCode(code)
        ? NormalizeCode(code)
        : throw new ArgumentException(
            "A reference-data code starts with a letter and holds up to 50 letters, digits, dashes or underscores.",
            nameof(code));

    private static string RequireText(string? value, int maxLength, string message)
    {
        var trimmed = (value ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            throw new ArgumentException(message, nameof(value));
        }

        return trimmed.Length > maxLength
            ? throw new ArgumentException($"Value cannot exceed {maxLength} characters.", nameof(value))
            : trimmed;
    }

    private static string? OptionalText(string? value, int maxLength)
    {
        var trimmed = (value ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            return null;
        }

        return trimmed.Length > maxLength
            ? throw new ArgumentException($"Value cannot exceed {maxLength} characters.", nameof(value))
            : trimmed;
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
