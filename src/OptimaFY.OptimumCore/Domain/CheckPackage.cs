namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A package design in the global catalogue: a named, priced set of checks with 1..N members. It is the
/// unit a client subscribes to (D6); the members and the price live in the immutable version rows, so a
/// price change is a new version and a copy a client already took never moves.
/// </summary>
public sealed class CoreCheckPackage
{
    public const int MaxPackageCodeLength = 50;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Unique across the platform, upper snake case, e.g. <c>PACK_STANDARD</c>.</summary>
    public string PackageCode { get; private set; } = string.Empty;

    /// <summary>Case-folded copy so a lookup is provider-independent.</summary>
    public string PackageCodeNormalized { get; private set; } = string.Empty;

    public string PackageNameEn { get; private set; } = string.Empty;

    public string? PackageNameAr { get; private set; }

    public string DescriptionEn { get; private set; } = string.Empty;

    public string? DescriptionAr { get; private set; }

    /// <summary>The price and currency of the current version, denormalised so a list can show them.</summary>
    public decimal CurrentPrice { get; private set; }

    public string CurrentCurrency { get; private set; } = string.Empty;

    public int CurrentCheckCount { get; private set; }

    public DefinitionStatus Status { get; private set; } = DefinitionStatus.Draft;

    public int CurrentVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CoreCheckPackage Create(
        string packageCode,
        string packageNameEn,
        string descriptionEn,
        DateTimeOffset now,
        string? packageNameAr = null,
        string? descriptionAr = null)
    {
        var code = Normalize(packageCode);

        return new CoreCheckPackage
        {
            PackageCode = code,
            PackageCodeNormalized = Normalize(code),
            PackageNameEn = (packageNameEn ?? string.Empty).Trim(),
            PackageNameAr = Blank(packageNameAr),
            DescriptionEn = (descriptionEn ?? string.Empty).Trim(),
            DescriptionAr = Blank(descriptionAr),
            Status = DefinitionStatus.Draft,
            CreatedAt = now,
        };
    }

    /// <summary>Publishes the next version and republishes the header's price/count from it.</summary>
    public void Publish(int version, DateTimeOffset now, decimal price, string currency, int checkCount)
    {
        if (version <= CurrentVersion)
        {
            throw new InvalidOperationException(
                $"Version {version} does not supersede the current version {CurrentVersion}.");
        }

        CurrentVersion = version;
        CurrentPrice = price;
        CurrentCurrency = (currency ?? string.Empty).Trim().ToUpperInvariant();
        CurrentCheckCount = checkCount;
        Status = DefinitionStatus.Published;
        UpdatedAt = now;
    }

    public void Describe(
        string packageNameEn,
        string descriptionEn,
        DateTimeOffset now,
        string? packageNameAr = null,
        string? descriptionAr = null)
    {
        PackageNameEn = (packageNameEn ?? string.Empty).Trim();
        PackageNameAr = Blank(packageNameAr);
        DescriptionEn = (descriptionEn ?? string.Empty).Trim();
        DescriptionAr = Blank(descriptionAr);
        UpdatedAt = now;
    }

    public void Retire(DateTimeOffset now)
    {
        Status = DefinitionStatus.Retired;
        UpdatedAt = now;
    }

    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsValidCode(string? code)
    {
        var value = Normalize(code);

        return value.Length is > 0 and <= MaxPackageCodeLength
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>One immutable published body of a <see cref="CoreCheckPackage"/>: the members and the price.</summary>
public sealed class CoreCheckPackageVersion
{
    public Guid PackageDefinitionId { get; private set; }

    public int Version { get; private set; }

    public string DefinitionJson { get; private set; } = string.Empty;

    public string Fingerprint { get; private set; } = string.Empty;

    public int CheckCount { get; private set; }

    public decimal Price { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public DateTimeOffset PublishedAt { get; private set; }

    public string PublishedBy { get; private set; } = string.Empty;

    public static CoreCheckPackageVersion Publish(
        Guid packageDefinitionId,
        int version,
        string definitionJson,
        string fingerprint,
        int checkCount,
        decimal price,
        string currency,
        DateTimeOffset now,
        string publishedBy) => new()
    {
        PackageDefinitionId = packageDefinitionId,
        Version = version,
        DefinitionJson = definitionJson,
        Fingerprint = fingerprint,
        CheckCount = checkCount,
        Price = price,
        Currency = (currency ?? string.Empty).Trim().ToUpperInvariant(),
        PublishedAt = now,
        PublishedBy = string.IsNullOrWhiteSpace(publishedBy) ? "system" : publishedBy,
    };
}

/// <summary>
/// A package a client offers: a frozen copy of one published global package version, or a package the
/// client's own team authored. Keyed per client by <see cref="PackageCode"/>; the price is frozen with it,
/// so a re-priced catalogue version cannot change what an agreed package costs.
/// <para>
/// A client may offer several packages (decision 4): each code has one active version and a case picks
/// exactly one of them when it starts. <see cref="Version"/> is the client-side revision counter, not the
/// catalogue's - an authored package has no catalogue version to point at.
/// </para>
/// </summary>
public sealed class ClientCheckPackage
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>The catalogue package this was copied from, or <see cref="Guid.Empty"/> when authored.</summary>
    public Guid SourcePackageDefinitionId { get; private set; }

    public int SourceVersion { get; private set; }

    public string PackageCode { get; private set; } = string.Empty;

    public string PackageNameEn { get; private set; } = string.Empty;

    public string? PackageNameAr { get; private set; }

    public string? DescriptionEn { get; private set; }

    public string? DescriptionAr { get; private set; }

    /// <summary>The frozen package body (members, price, currency). Never re-read from the catalogue.</summary>
    public string DefinitionJson { get; private set; } = string.Empty;

    public decimal Price { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>
    /// When true the headline <see cref="Price"/> already includes tax, so a quote does not add any and an
    /// invoice prints it as-is (decision 8: a flag, never a tax rule engine).
    /// </summary>
    public bool IsPriceInclusiveWithTax { get; private set; }

    public ClientPackageOrigin Origin { get; private set; } = ClientPackageOrigin.Catalog;

    /// <summary>The client-side revision: 1 for the first offer, incremented on every revision.</summary>
    public int Version { get; private set; } = 1;

    public ConfigurationStatus Status { get; private set; } = ConfigurationStatus.Active;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ClientCheckPackage Adopt(
        Guid clientId,
        Guid sourcePackageDefinitionId,
        int sourceVersion,
        string packageCode,
        string packageNameEn,
        string definitionJson,
        decimal price,
        string currency,
        string createdBy,
        DateTimeOffset now,
        string? packageNameAr = null,
        ClientPackageOrigin origin = ClientPackageOrigin.Catalog,
        int version = 1,
        bool isPriceInclusiveWithTax = false,
        string? descriptionEn = null,
        string? descriptionAr = null) => new()
    {
        ClientId = clientId,
        SourcePackageDefinitionId = sourcePackageDefinitionId,
        SourceVersion = sourceVersion,
        PackageCode = (packageCode ?? string.Empty).Trim().ToUpperInvariant(),
        PackageNameEn = (packageNameEn ?? string.Empty).Trim(),
        PackageNameAr = Blank(packageNameAr),
        DescriptionEn = Blank(descriptionEn),
        DescriptionAr = Blank(descriptionAr),
        DefinitionJson = definitionJson,
        Price = price,
        Currency = (currency ?? string.Empty).Trim().ToUpperInvariant(),
        IsPriceInclusiveWithTax = isPriceInclusiveWithTax,
        Origin = origin,
        Version = version,
        Status = ConfigurationStatus.Active,
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    /// <summary>The row is replaced by a fresh copy; this one keeps its body and is only marked retired.</summary>
    public void Retire() => Retire(DateTimeOffset.UtcNow);

    public void Retire(DateTimeOffset now)
    {
        Status = ConfigurationStatus.Retired;
        RetiredAt = now;
        UpdatedAt = now;
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
