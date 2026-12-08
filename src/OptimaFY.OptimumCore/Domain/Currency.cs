namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A currency in the platform's reference data (ISO 4217). <see cref="DecimalPlaces"/> is the precision
/// money in this currency is stored and rendered with: the application never rounds an amount, it
/// renders it at the precision the administrator maintains on the currency master.
/// </summary>
public sealed class Currency
{
    public const int CodeLength = 3;
    public const int MinDecimalPlaces = 0;
    public const int MaxDecimalPlaces = 4;

    /// <summary>ISO 4217 alphabetic code, upper case. The business key.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>Case-folded copy so a lookup is provider-independent.</summary>
    public string CodeNormalized { get; private set; } = string.Empty;

    public string NameEn { get; private set; } = string.Empty;

    public string? NameAr { get; private set; }

    /// <summary>The glyph the UI prints, e.g. <c>SAR</c> or <c>ر.س</c>. Optional.</summary>
    public string? Symbol { get; private set; }

    /// <summary>0-4. Gulf dinars use 3, JPY uses 0, most use 2.</summary>
    public byte DecimalPlaces { get; private set; } = 2;

    public bool IsActive { get; private set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static Currency Create(string code, string nameEn, DateTimeOffset now, byte decimalPlaces = 2,
        string? nameAr = null, string? symbol = null) => new()
    {
        Code = Conform(code),
        CodeNormalized = Normalize(code),
        NameEn = LookupText.Require(nameEn, 120, "A currency name is required."),
        NameAr = LookupText.Optional(nameAr, 120),
        Symbol = LookupText.Optional(symbol, 12),
        DecimalPlaces = ValidPrecision(decimalPlaces),
        IsActive = true,
        CreatedAt = now,
    };

    public void Describe(string nameEn, byte decimalPlaces, DateTimeOffset now, string? nameAr = null,
        string? symbol = null)
    {
        NameEn = LookupText.Require(nameEn, 120, "A currency name is required.");
        NameAr = LookupText.Optional(nameAr, 120);
        Symbol = LookupText.Optional(symbol, 12);
        DecimalPlaces = ValidPrecision(decimalPlaces);
        UpdatedAt = now;
    }

    public void SetActive(bool active, DateTimeOffset now)
    {
        IsActive = active;
        UpdatedAt = now;
    }

    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsValidCode(string? code)
    {
        var value = Normalize(code);

        return value.Length == CodeLength && value.All(char.IsAsciiLetter);
    }

    public static bool IsValidPrecision(int decimalPlaces) =>
        decimalPlaces is >= MinDecimalPlaces and <= MaxDecimalPlaces;

    private static string Conform(string code) => IsValidCode(code)
        ? Normalize(code)
        : throw new ArgumentException("A currency code is three letters (ISO 4217).", nameof(code));

    private static byte ValidPrecision(byte decimalPlaces) => IsValidPrecision(decimalPlaces)
        ? decimalPlaces
        : throw new ArgumentException(
            $"A currency allows {MinDecimalPlaces}-{MaxDecimalPlaces} decimal places.", nameof(decimalPlaces));
}
