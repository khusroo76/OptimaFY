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
        string? descriptionAr = null)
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
            Status = DefinitionStatus.Draft,
            CreatedAt = now,
        };
    }

    public void Publish(int version, DateTimeOffset now)
    {
        if (version <= CurrentVersion)
        {
            throw new InvalidOperationException(
                $"Version {version} does not supersede the current version {CurrentVersion}.");
        }

        CurrentVersion = version;
        Status = DefinitionStatus.Published;
        UpdatedAt = now;
    }

    public void Describe(
        string checkNameEn,
        string descriptionEn,
        DateTimeOffset now,
        string? checkNameAr = null,
        string? descriptionAr = null)
    {
        CheckNameEn = (checkNameEn ?? string.Empty).Trim();
        CheckNameAr = Blank(checkNameAr);
        DescriptionEn = (descriptionEn ?? string.Empty).Trim();
        DescriptionAr = Blank(descriptionAr);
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

    public DateTimeOffset PublishedAt { get; private set; }

    public string PublishedBy { get; private set; } = string.Empty;

    public static CoreCheckDefinitionVersion Publish(
        Guid checkDefinitionId,
        int version,
        string definitionJson,
        string fingerprint,
        int fieldCount,
        DateTimeOffset now,
        string publishedBy) => new()
    {
        CheckDefinitionId = checkDefinitionId,
        Version = version,
        DefinitionJson = definitionJson,
        Fingerprint = fingerprint,
        FieldCount = fieldCount,
        PublishedAt = now,
        PublishedBy = string.IsNullOrWhiteSpace(publishedBy) ? "system" : publishedBy,
    };
}
