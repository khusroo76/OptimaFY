namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A country in the platform's reference data (ISO 3166-1 alpha-2). Countries are <em>data</em>, not an
/// enum: the onboarding screen offers them in a picker and an administrator maintains them in the
/// reference-data module, so adding a market never needs a deployment.
/// </summary>
public sealed class Country
{
    public const int CodeLength = 2;

    /// <summary>ISO 3166-1 alpha-2, upper case. The business key.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>Case-folded copy so a lookup is provider-independent.</summary>
    public string CodeNormalized { get; private set; } = string.Empty;

    public string NameEn { get; private set; } = string.Empty;

    public string? NameAr { get; private set; }

    /// <summary>International dialling prefix without the plus, e.g. <c>966</c>. Optional.</summary>
    public string? PhoneCode { get; private set; }

    public bool IsActive { get; private set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static Country Create(string code, string nameEn, DateTimeOffset now, string? nameAr = null,
        string? phoneCode = null) => new()
    {
        Code = Conform(code),
        CodeNormalized = Normalize(code),
        NameEn = LookupText.Require(nameEn, 120, "A country name is required."),
        NameAr = LookupText.Optional(nameAr, 120),
        PhoneCode = LookupText.Optional(phoneCode, 8),
        IsActive = true,
        CreatedAt = now,
    };

    public void Describe(string nameEn, DateTimeOffset now, string? nameAr = null, string? phoneCode = null)
    {
        NameEn = LookupText.Require(nameEn, 120, "A country name is required.");
        NameAr = LookupText.Optional(nameAr, 120);
        PhoneCode = LookupText.Optional(phoneCode, 8);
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

    private static string Conform(string code) => IsValidCode(code)
        ? Normalize(code)
        : throw new ArgumentException("A country code is two letters (ISO 3166-1 alpha-2).", nameof(code));
}

/// <summary>The two text helpers both lookup entities validate with, so their rules cannot drift apart.</summary>
internal static class LookupText
{
    public static string Require(string? value, int maxLength, string message)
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

    public static string? Optional(string? value, int maxLength)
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
}
