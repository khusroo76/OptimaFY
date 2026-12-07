using System.Text.Json;
using System.Text.RegularExpressions;
using OptimaFY.Core.Common.Errors;

namespace OptimaFY.OptimumCore.Application.Definitions;

/// <summary>
/// The seven field data types the check builder offers. This is a closed list on purpose: the validator
/// is hand-written (there is no JSON-schema library in the solution), so every type here has a matching
/// validation branch and nothing else can be smuggled into a definition.
/// </summary>
public static class CheckFieldTypes
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Date = "date";
    public const string Boolean = "boolean";
    public const string Email = "email";
    public const string Dropdown = "dropdown";
    public const string MultiSelect = "multiselect";

    public static readonly string[] All = [Text, Number, Date, Boolean, Email, Dropdown, MultiSelect];

    public static bool IsKnown(string? dataType) =>
        dataType is not null && All.Contains(dataType, StringComparer.Ordinal);
}

/// <summary>One field of a published check definition body.</summary>
public sealed record CheckFieldSchema(
    string Code,
    string Label,
    string DataType,
    bool Required,
    IReadOnlyList<string>? Options = null,
    string? Pattern = null,
    int? MinLength = null,
    int? MaxLength = null,
    decimal? Min = null,
    decimal? Max = null);

/// <summary>
/// The parsed and structurally validated body of a check definition version:
/// <c>{ "code", "title", "fields": [...] }</c>. Parsing it once at publish time is what keeps the
/// runtime validation path a pure lookup instead of a schema interpretation.
/// </summary>
public sealed record CheckDefinitionSchema(string Code, string Title, IReadOnlyList<CheckFieldSchema> Fields)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    /// <summary>The canonical form stored in the version row: stable key order, no whitespace.</summary>
    public string ToCanonicalJson() => JsonSerializer.Serialize(this, JsonOptions);
}
