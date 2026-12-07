using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace OptimaFY.OptimumCore.Application.Definitions;

/// <summary>
/// One check inside a package. <see cref="IsOptional"/> is what makes a package quote interesting (D4):
/// an optional member is not dispatched unless the applicant selected it, and it carries its own price.
/// </summary>
public sealed record CheckPackageMemberSchema(
    string CheckCode,
    bool IsOptional = false,
    decimal? UnitCost = null);

/// <summary>
/// The published body of a package version:
/// <c>{ "code", "title", "titleAr", "price", "currency", "checks": [ … ] }</c>.
/// The body is the contract a client copies; the catalogue header only carries the current one.
/// </summary>
public sealed record CheckPackageSchema(
    string Code,
    string Title,
    string? TitleAr,
    decimal Price,
    string Currency,
    IReadOnlyList<CheckPackageMemberSchema> Checks)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>The canonical form stored in the version row: stable order, no whitespace, no nulls.</summary>
    public string ToCanonicalJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static CheckPackageSchema? Parse(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<CheckPackageSchema>(json, JsonOptions);

    /// <summary>Only the members that are always dispatched.</summary>
    public IReadOnlyList<string> RequiredCheckCodes => Checks
        .Where(member => !member.IsOptional)
        .Select(member => member.CheckCode)
        .ToArray();

    public IReadOnlyList<string> AllCheckCodes => Checks.Select(member => member.CheckCode).ToArray();

    /// <summary>Package price plus the unit cost of every optional member that was selected (D4).</summary>
    public decimal Quote(IEnumerable<string>? selectedOptionalCheckCodes)
    {
        var selected = new HashSet<string>(
            (selectedOptionalCheckCodes ?? []).Select(code => (code ?? string.Empty).Trim()),
            StringComparer.OrdinalIgnoreCase);

        var extras = Checks
            .Where(member => member.IsOptional && selected.Contains(member.CheckCode))
            .Sum(member => member.UnitCost ?? 0m);

        return Price + extras;
    }
}
