namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A word or phrase an applicant uses for a check, scoped to one client (D5). Two clients may use the same
/// word for different checks, which is why the uniqueness rule is <c>(ClientId, KeywordNormalized)</c> and
/// never the keyword alone.
/// </summary>
public sealed class ClientCheckKeyword
{
    public const int MaxKeywordLength = 100;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>The check the keyword resolves to. Always a check the client has adopted.</summary>
    public string CheckCode { get; private set; } = string.Empty;

    /// <summary>What the applicant writes, e.g. "شهادة خبرة" or "experience letter".</summary>
    public string Keyword { get; private set; } = string.Empty;

    /// <summary>Case-folded, whitespace-collapsed copy; every lookup goes through this column.</summary>
    public string KeywordNormalized { get; private set; } = string.Empty;

    /// <summary><c>en</c> or <c>ar</c>; free text the UI uses to pick a keyboard, not a gate.</summary>
    public string Language { get; private set; } = LanguageCode.English;

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ClientCheckKeyword Add(
        Guid clientId,
        string checkCode,
        string keyword,
        string? language,
        string createdBy,
        DateTimeOffset now) => new()
    {
        ClientId = clientId,
        CheckCode = CoreCheckDefinition.Normalize(checkCode),
        Keyword = Collapse(keyword),
        KeywordNormalized = Normalize(keyword),
        Language = LanguageCode.Normalise(language),
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    /// <summary>Trims and collapses runs of whitespace, so "degree   attestation" == "degree attestation".</summary>
    public static string Collapse(string? keyword) =>
        string.Join(' ', (keyword ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The case-folded form the unique index and every lookup use.</summary>
    public static string Normalize(string? keyword) => Collapse(keyword).ToUpperInvariant();

    public static bool IsValidKeyword(string? keyword)
    {
        var collapsed = Collapse(keyword);

        return collapsed.Length is > 0 and <= MaxKeywordLength;
    }
}

/// <summary>The two labels a keyword may be authored in. Anything else is treated as English.</summary>
public static class LanguageCode
{
    public const string English = "en";
    public const string Arabic = "ar";

    public static string Normalise(string? language) =>
        string.Equals((language ?? string.Empty).Trim(), Arabic, StringComparison.OrdinalIgnoreCase)
            ? Arabic
            : English;
}
