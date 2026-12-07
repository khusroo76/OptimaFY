namespace OptimaFY.Core.Domain.Spokes;

/// <summary>
/// The family a check belongs to. A string rather than an enum on purpose: a client may define checks
/// the platform has never heard of, and a new family must not require a deployment. Education,
/// Employment and Certification are the seeded examples, not the set.
/// <para>
/// The check <em>code</em> is the identity of a check; the family is only how checks are grouped and
/// reported. Two checks of the same family are two checks, never one.
/// </para>
/// </summary>
public static class CheckFamily
{
    public const string Education = "Education";
    public const string Employment = "Employment";
    public const string Certification = "Certification";

    /// <summary>The bucket for a check whose definition declared no family (definitions predating families).</summary>
    public const string Other = "Other";

    /// <summary>The families the platform seeds in its own catalogue. A client may use any other value.</summary>
    public static readonly IReadOnlyList<string> Known = [Education, Employment, Certification];

    private static readonly Dictionary<string, string> BySpokeName = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(SpokeType.Education)] = Education,
        [nameof(SpokeType.Employment)] = Employment,
        [nameof(SpokeType.Certification)] = Certification,
    };

    /// <summary>
    /// Trims a family and canonicalises the seeded three. Any other value is kept as the client wrote it
    /// (only trimmed), and an empty value becomes <see cref="Other"/>.
    /// </summary>
    public static string Normalise(string? family)
    {
        var value = (family ?? string.Empty).Trim();

        if (value.Length == 0)
        {
            return Other;
        }

        foreach (var known in Known)
        {
            if (string.Equals(known, value, StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }

        return value;
    }

    public static bool IsKnown(string? family) =>
        family is not null && Known.Any(known => string.Equals(known, family.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The family the legacy three-value spoke enum implies.</summary>
    public static string FromSpokeType(SpokeType type) =>
        BySpokeName.TryGetValue(type.ToString(), out var family) ? family : Other;

    /// <summary>
    /// The family implied by a legacy check code such as <c>EDUCATION</c> or <c>EDUCATION_CREDENTIAL</c>.
    /// Used only when a definition predates families, so a case pinned to an old definition still groups
    /// under the right heading instead of falling into <see cref="Other"/>.
    /// </summary>
    public static string FromCheckCode(string? checkCode)
    {
        var code = (checkCode ?? string.Empty).Trim();

        if (code.Length == 0)
        {
            return Other;
        }

        var head = code.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? code;

        return BySpokeName.TryGetValue(head, out var family) ? family : Other;
    }

    /// <summary>The legacy spoke a family maps onto, or null when the family is not one of the three.</summary>
    public static SpokeType? ToSpokeType(string? family) =>
        (family ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "education" => SpokeType.Education,
            "employment" => SpokeType.Employment,
            "certification" => SpokeType.Certification,
            _ => null,
        };
}
