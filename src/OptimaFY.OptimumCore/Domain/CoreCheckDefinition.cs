namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A check design in the global catalogue. The <see cref="CheckCode"/> is unique across the platform
/// and is the key a client adopts by; the body of each published version lives in
/// <see cref="CoreCheckDefinitionVersion"/>.
/// </summary>
public sealed class CoreCheckDefinition
{
    public const int MaxCheckCodeLength = 50;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Unique across the platform, upper snake case, e.g. <c>SALARY_CERTIFICATE</c>.</summary>
    public string CheckCode { get; private set; } = string.Empty;

    /// <summary>Case-folded copy so a lookup is provider-independent.</summary>
    public string CheckCodeNormalized { get; private set; } = string.Empty;

    public string CheckNameEn { get; private set; } = string.Empty;

    public string? CheckNameAr { get; private set; }

    public string DescriptionEn { get; private set; } = string.Empty;

    public string? DescriptionAr { get; private set; }

    /// <summary>
    /// The reporting family this check belongs to (Education, Employment, Certification, or any value a
    /// client invents - families are data, D1). Null while the draft declares none; publishing requires one,
    /// because a check nothing can group has no place in a report.
    /// </summary>
    public string? Family { get; private set; }

    public DefinitionStatus Status { get; private set; } = DefinitionStatus.Draft;

    public int CurrentVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CoreCheckDefinition Create(
        string checkCode,
        string checkNameEn,
        string descriptionEn,
        DateTimeOffset now,
        string? checkNameAr = null,
        string? descriptionAr = null,
        string? family = null)
    {
        var code = Normalize(checkCode);

        return new CoreCheckDefinition
        {
            CheckCode = code,
            CheckCodeNormalized = Normalize(code),
            CheckNameEn = (checkNameEn ?? string.Empty).Trim(),
            CheckNameAr = Blank(checkNameAr),
            DescriptionEn = (descriptionEn ?? string.Empty).Trim(),
            DescriptionAr = Blank(descriptionAr),
            Family = Blank(family),
            Status = DefinitionStatus.Draft,
            CreatedAt = now,
        };
    }

    /// <summary>
    /// Publishes the next version. The family is frozen onto the version with the body, so a copy taken
    /// from it groups the same way forever - even if the catalogue's own heading is reworded later.
    /// </summary>
    public void Publish(int version, DateTimeOffset now, string? family = null)
    {
        if (version <= CurrentVersion)
        {
            throw new InvalidOperationException(
                $"Version {version} does not supersede the current version {CurrentVersion}.");
        }

        CurrentVersion = version;
        Family = Blank(family) ?? Family;
        Status = DefinitionStatus.Published;
        UpdatedAt = now;
    }

    /// <summary>Edits the descriptive half of a draft or published check. The code never changes.</summary>
    public void Describe(
        string checkNameEn,
        string descriptionEn,
        DateTimeOffset now,
        string? checkNameAr = null,
        string? descriptionAr = null,
        string? family = null)
    {
        CheckNameEn = (checkNameEn ?? string.Empty).Trim();
        CheckNameAr = Blank(checkNameAr);
        DescriptionEn = (descriptionEn ?? string.Empty).Trim();
        DescriptionAr = Blank(descriptionAr);

        if (!string.IsNullOrWhiteSpace(family))
        {
            Family = family.Trim();
        }

        UpdatedAt = now;
    }

    /// <summary>
    /// Withdraws the design from adoption. Published versions stay on disk - the copies clients took from
    /// them must remain explainable - but nothing may adopt the check any more. The caller has already
    /// proved that no in-flight case is still running it.
    /// </summary>
    public void Retire(DateTimeOffset now)
    {
        Status = DefinitionStatus.Retired;
        UpdatedAt = now;
    }

    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsValidCode(string? code)
    {
        var value = Normalize(code);

        return value.Length is > 0 and <= MaxCheckCodeLength
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// One immutable published body of a <see cref="CoreCheckDefinition"/>. Like its workflow
/// counterpart there is no update path: a new schema is a new version.
/// </summary>
public sealed class CoreCheckDefinitionVersion
{
    public Guid CheckDefinitionId { get; private set; }

    public int Version { get; private set; }

    public string DefinitionJson { get; private set; } = string.Empty;

    public string Fingerprint { get; private set; } = string.Empty;

    public int FieldCount { get; private set; }

    /// <summary>The family in force when this body was published; frozen with it, never re-read.</summary>
    public string Family { get; private set; } = string.Empty;

    public DateTimeOffset PublishedAt { get; private set; }

    public string PublishedBy { get; private set; } = string.Empty;

    public static CoreCheckDefinitionVersion Publish(
        Guid checkDefinitionId,
        int version,
        string definitionJson,
        string fingerprint,
        int fieldCount,
        DateTimeOffset now,
        string publishedBy,
        string family = "") => new()
    {
        CheckDefinitionId = checkDefinitionId,
        Version = version,
        DefinitionJson = definitionJson,
        Fingerprint = fingerprint,
        FieldCount = fieldCount,
        Family = (family ?? string.Empty).Trim(),
        PublishedAt = now,
        PublishedBy = string.IsNullOrWhiteSpace(publishedBy) ? "system" : publishedBy,
    };
}
