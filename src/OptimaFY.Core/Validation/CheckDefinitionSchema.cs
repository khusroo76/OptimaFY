using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace OptimaFY.Core.Validation;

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

/// <summary>
/// One option of a <c>dropdown</c> or <c>multiselect</c> field.
/// <para>
/// <see cref="Value"/> is the datum: it is what the caller submits, what submitted data is compared
/// against, and what is stored. The labels are presentation only, so translating them can never change
/// what a submission means - which is why an option may be written as a bare string (<c>"A"</c>) when its
/// label is its value, and as an object when it needs translating.
/// </para>
/// </summary>
[JsonConverter(typeof(CheckOptionJsonConverter))]
public sealed record CheckOptionSchema(string Value, string? LabelEn = null, string? LabelAr = null)
{
    /// <summary>True when the option carries at least one display label; drives the compact JSON form.</summary>
    public bool IsLabelled => LabelEn is not null || LabelAr is not null;

    public string DisplayEn() => LabelEn ?? Value;

    /// <summary>Arabic first, then English, then the raw value: a screen never shows an empty option.</summary>
    public string DisplayAr() => LabelAr ?? LabelEn ?? Value;
}

/// <summary>One field of a published check definition body.</summary>
public sealed record CheckFieldSchema(
    string Code,
    string Label,
    string? LabelAr,
    string DataType,
    bool Required,
    IReadOnlyList<CheckOptionSchema>? Options = null,
    string? Pattern = null,
    int? MinLength = null,
    int? MaxLength = null,
    decimal? Min = null,
    decimal? Max = null,
    string? OptionsFrom = null)
{
    /// <summary>True for the two field types that carry options at all.</summary>
    [JsonIgnore]
    public bool TakesOptions => DataType is CheckFieldTypes.Dropdown or CheckFieldTypes.MultiSelect;

    /// <summary>
    /// True when the author named a reference-data set but the options are not frozen yet: the publisher
    /// still has to resolve <see cref="OptionsFrom"/> once and write the result into <see cref="Options"/>.
    /// </summary>
    [JsonIgnore]
    public bool NeedsOptionResolution =>
        TakesOptions && OptionsFrom is { Length: > 0 } && Options is not { Count: > 0 };
}

/// <summary>
/// The parsed and structurally validated body of a check definition version:
/// <c>{ "code", "title", "titleAr", "fields": [...] }</c>. Parsing it once at publish time is what keeps
/// the runtime validation path a pure lookup instead of a schema interpretation.
/// <para>
/// <see cref="TitleAr"/> and every field's label pair are what an inspector in the field actually reads,
/// so a <em>newly published</em> version must supply them - see <c>CheckDefinitionValidator</c>. Copies
/// published before that rule existed still parse, with the Arabic key absent.
/// </para>
/// </summary>
public sealed record CheckDefinitionSchema(
    string Code,
    string Title,
    string? TitleAr,
    IReadOnlyList<CheckFieldSchema> Fields)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // Arabic is written as Arabic, not as \u06XX escapes: this document is read by people -
        // an auditor replaying the audit trail, a support engineer reading a frozen copy. HTML-
        // sensitive characters stay escaped, so the relaxed encoder is not used here.
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>The canonical form stored in the version row: stable key order, no whitespace, no nulls.</summary>
    public string ToCanonicalJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>True when at least one field still points at reference data instead of carrying options.</summary>
    [JsonIgnore]
    public bool NeedsOptionResolution =>
        Fields is { Count: > 0 } && Fields.Any(f => f.NeedsOptionResolution);

}

/// <summary>
/// Reads an option in either shape and writes the compact one back.
/// <para>
/// The asymmetry is deliberate. <em>Reading</em> accepts the bare string a value-only option has always
/// been, so every version ever published keeps parsing and a frozen client copy never becomes unreadable.
/// <em>Writing</em> emits the string again unless a label is present, so a definition that needs no
/// translated options produces the same JSON it did before this field existed - and therefore keeps its
/// fingerprint. Only options that were actually translated grow.
/// </para>
/// </summary>
internal sealed class CheckOptionJsonConverter : JsonConverter<CheckOptionSchema>
{
    public override CheckOptionSchema Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new CheckOptionSchema(reader.GetString() ?? string.Empty);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException(
                "An option must be a string, or an object carrying a 'value' and its labels.");
        }

        string? value = null;
        string? labelEn = null;
        string? labelAr = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            var name = reader.GetString();

            reader.Read();

            switch (name?.ToLowerInvariant())
            {
                case "value":
                    value = ReadString(ref reader, name);
                    break;

                case "labelen":
                    labelEn = ReadString(ref reader, name);
                    break;

                case "labelar":
                    labelAr = ReadString(ref reader, name);
                    break;

                default:
                    // Unknown keys are ignored rather than fatal: a newer producer may add one, and a
                    // frozen client copy must not stop validating because of it.
                    reader.Skip();
                    break;
            }
        }

        return new CheckOptionSchema(value ?? string.Empty, labelEn, labelAr);
    }

    public override void Write(
        Utf8JsonWriter writer,
        CheckOptionSchema value,
        JsonSerializerOptions options)
    {
        if (!value.IsLabelled)
        {
            writer.WriteStringValue(value.Value);
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("value", value.Value);

        if (value.LabelEn is not null)
        {
            writer.WriteString("labelEn", value.LabelEn);
        }

        if (value.LabelAr is not null)
        {
            writer.WriteString("labelAr", value.LabelAr);
        }

        writer.WriteEndObject();
    }

    private static string? ReadString(ref Utf8JsonReader reader, string? name) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Null => null,
        _ => throw new JsonException($"Option property '{name}' must be a string."),
    };
}
