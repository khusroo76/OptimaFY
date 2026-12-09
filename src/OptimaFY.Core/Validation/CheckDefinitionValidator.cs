using System.Text.Json;
using System.Text.RegularExpressions;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.Core.Validation;

/// <summary>
/// Structural validation of a check definition body, run once when a version is published.
/// Every rule the runtime validator relies on is proven here, so <c>CheckDataValidator</c> never has to
/// defend against a malformed schema.
/// <para>
/// Nothing in this file may take user input into a regular expression without pinning it: patterns are
/// compiled with <see cref="RegexOptions.NonBacktracking"/> and a match timeout, and a pattern that
/// needs backtracking (lookarounds, backreferences, atomic groups) is rejected outright.
/// </para>
/// </summary>
public static class CheckDefinitionValidator
{
    public const int MaxJsonBytes = 64 * 1024;
    public const int MaxFields = 200;
    public const int MaxOptions = 100;
    public const int MaxOptionLength = 200;
    public const int MaxPatternLength = 200;
    public const int MaxOptionSetLength = 50;
    public const int MaxLabelLength = 200;
    public const int MaxTextLength = 2000;

    internal static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    private static readonly Regex CodeShape = new(
        "^[A-Za-z][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>
    /// Parses and validates a body offered for publication. Arabic labels are <em>required</em> here:
    /// the field an inspector reads is the Arabic one, so a check authored in English only is not
    /// publishable. This is the only entry point a write path may use.
    /// </summary>
    public static Result<CheckDefinitionSchema> ParseForPublish(string? json) => Parse(json, requireArabic: true, allowFrozenOptions: false);

    /// <summary>
    /// Parses a body that is already stored - a published version, or a client's frozen copy of one.
    /// Arabic labels are not required, because a version published before the rule existed must keep
    /// validating forever: readers accept every document ever written, writers enforce today's rules.
    /// </summary>
    public static Result<CheckDefinitionSchema> ParseStored(string? json) => Parse(json, requireArabic: false, allowFrozenOptions: true);

    private static Result<CheckDefinitionSchema> Parse(
        string? json,
        bool requireArabic,
        bool allowFrozenOptions)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("fields", "A check definition body is required.");
        }

        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
        {
            return Fail("fields", $"A check definition body may not exceed {MaxJsonBytes} bytes.");
        }

        CheckDefinitionSchema? schema;

        try
        {
            schema = JsonSerializer.Deserialize<CheckDefinitionSchema>(json, CheckDefinitionSchema.JsonOptions);
        }
        catch (JsonException exception)
        {
            return Fail("fields", $"The body is not valid JSON: {exception.Message}");
        }

        return schema is null
            ? Fail("fields", "The body is not a JSON object.")
            : Validate(schema, requireArabic, allowFrozenOptions);
    }

    private static Result<CheckDefinitionSchema> Validate(
        CheckDefinitionSchema schema,
        bool requireArabic,
        bool allowFrozenOptions)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                list = [];
                errors[field] = list;
            }

            list.Add(message);
        }

        var code = (schema.Code ?? string.Empty).Trim();

        if (code.Length == 0)
        {
            Add("code", "A check code is required.");
        }
        else if (code.Length > 50 || !CodeShape.IsMatch(code))
        {
            Add("code", "A check code starts with a letter and holds up to 50 letters, digits, '_', '-' or '.'.");
        }

        if (string.IsNullOrWhiteSpace(schema.Title))
        {
            Add("title", "A title is required.");
        }
        else
        {
            ValidateLabelText(schema.Title.Trim(), "title", Add);
        }

        ValidateArabicLabel(schema.TitleAr, "titleAr", requireArabic, Add);

        if (schema.Fields is null || schema.Fields.Count == 0)
        {
            Add("fields", "A check needs at least one field.");
        }
        else if (schema.Fields.Count > MaxFields)
        {
            Add("fields", $"A check may not declare more than {MaxFields} fields.");
        }
        else
        {
            ValidateFields(schema.Fields, requireArabic, allowFrozenOptions, Add);
        }

        if (errors.Count > 0)
        {
            return Result<CheckDefinitionSchema>.Fail(AppError.Validation(
                errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal)));
        }

        return Result<CheckDefinitionSchema>.Ok(schema with
        {
            Code = code,
            Title = schema.Title.Trim(),
            TitleAr = Blank(schema.TitleAr),
            Fields = schema.Fields!.Select(Normalise).ToArray(),
        });
    }

    private static void ValidateFields(
        IReadOnlyList<CheckFieldSchema> fields,
        bool requireArabic,
        bool allowFrozenOptions,
        Action<string, string> add)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var at = $"fields[{index}]";
            var code = (field.Code ?? string.Empty).Trim();

            if (code.Length == 0)
            {
                add(at, "A field code is required.");
            }
            else if (code.Length > 50 || !CodeShape.IsMatch(code))
            {
                add(at, "A field code starts with a letter and holds up to 50 letters, digits, '_', '-' or '.'.");
            }
            else if (!seen.Add(code))
            {
                add(at, $"Field code '{code}' is declared twice.");
            }

            if (string.IsNullOrWhiteSpace(field.Label))
            {
                add(at, "A field label is required.");
            }
            else
            {
                ValidateLabelText(field.Label.Trim(), at, add);
            }

            ValidateArabicLabel(field.LabelAr, at, requireArabic, add);

            if (!CheckFieldTypes.IsKnown(field.DataType))
            {
                add(at, $"Unsupported field type '{field.DataType}'. " +
                        $"Use one of: {string.Join(", ", CheckFieldTypes.All)}.");
                continue;
            }

            ValidateOptions(field, at, allowFrozenOptions, add);
            ValidateBounds(field, at, add);
            ValidatePattern(field, at, add);
        }
    }

    private static void ValidateOptions(
        CheckFieldSchema field,
        string at,
        bool allowFrozenOptions,
        Action<string, string> add)
    {
        var needsOptions = field.DataType is CheckFieldTypes.Dropdown or CheckFieldTypes.MultiSelect;
        var source = string.IsNullOrWhiteSpace(field.OptionsFrom) ? null : field.OptionsFrom.Trim();

        if (source is not null && !needsOptions)
        {
            add(at, $"Field type {field.DataType} does not accept an options source.");
            return;
        }

        // Both are refused in a body offered for publication, because nothing has resolved the set yet: a body
        // that claims a set and also brings its own options would store the author's list under the set's name.
        // A frozen body is the one exception - there the options <em>are</em> the set's, read at publish time, and
        // the key stays beside them as provenance.
        if (!allowFrozenOptions && source is not null && field.Options is { Count: > 0 })
        {
            add(at, "A field takes either an options source or its own options, not both.");
            return;
        }

        if (source is not null)
        {
            if (source.Length > MaxOptionSetLength || !CodeShape.IsMatch(source))
            {
                add(at, "An option source is a reference-data set key: it starts with a letter and holds up to " +
                        $"{MaxOptionSetLength} letters, digits, underscores, dashes or dots.");
            }

            // The options themselves are frozen by the publisher: the only place that can read the masters.
            return;
        }

        if (!needsOptions)
        {
            if (field.Options is { Count: > 0 })
            {
                add(at, $"Field type '{field.DataType}' does not accept options.");
            }

            return;
        }

        if (field.Options is null || field.Options.Count == 0)
        {
            add(at, $"Field type '{field.DataType}' needs at least one option.");
            return;
        }

        if (field.Options.Count > MaxOptions)
        {
            add(at, $"A field may not declare more than {MaxOptions} options.");
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var option in field.Options)
        {
            if (option is null)
            {
                add(at, "An option cannot be null.");
                continue;
            }

            var value = (option.Value ?? string.Empty).Trim();

            if (value.Length == 0)
            {
                add(at, "Options cannot be blank.");
            }
            else if (value.Length > MaxOptionLength)
            {
                add(at, $"An option may not exceed {MaxOptionLength} characters.");
            }
            else if (!seen.Add(value))
            {
                add(at, $"Option '{value}' is declared twice.");
            }

            if (!string.IsNullOrWhiteSpace(option.LabelEn))
            {
                ValidateLabelText(option.LabelEn.Trim(), at, add);
            }

            if (!string.IsNullOrWhiteSpace(option.LabelAr))
            {
                ValidateLabelText(option.LabelAr.Trim(), at, add);
            }
        }
    }

    private static void ValidateBounds(CheckFieldSchema field, string at, Action<string, string> add)
    {
        switch (field.DataType)
        {
            case CheckFieldTypes.Text:
            case CheckFieldTypes.Email:
                if (field.MinLength is < 0)
                {
                    add(at, "minLength cannot be negative.");
                }

                if (field.MaxLength is < 1 or > MaxTextLength)
                {
                    add(at, $"maxLength must be between 1 and {MaxTextLength}.");
                }

                if (field.MinLength is { } min && field.MaxLength is { } max && min > max)
                {
                    add(at, "minLength cannot exceed maxLength.");
                }

                if (field.Min is not null || field.Max is not null)
                {
                    add(at, $"Field type '{field.DataType}' does not accept a numeric range.");
                }

                break;

            case CheckFieldTypes.Number:
                if (field.Min is { } floor && field.Max is { } ceiling && floor > ceiling)
                {
                    add(at, "min cannot exceed max.");
                }

                if (field.MinLength is not null || field.MaxLength is not null)
                {
                    add(at, "A number field does not accept minLength/maxLength.");
                }

                break;

            default:
                if (field.Min is not null || field.Max is not null
                    || field.MinLength is not null || field.MaxLength is not null)
                {
                    add(at, $"Field type '{field.DataType}' does not accept bounds.");
                }

                break;
        }
    }

    private static void ValidatePattern(CheckFieldSchema field, string at, Action<string, string> add)
    {
        if (string.IsNullOrWhiteSpace(field.Pattern))
        {
            return;
        }

        if (field.DataType is not (CheckFieldTypes.Text or CheckFieldTypes.Email))
        {
            add(at, $"Field type '{field.DataType}' does not accept a pattern.");
            return;
        }

        if (field.Pattern.Length > MaxPatternLength)
        {
            add(at, $"A pattern may not exceed {MaxPatternLength} characters.");
            return;
        }

        try
        {
            // NonBacktracking throws for lookarounds, backreferences and atomic groups: exactly the
            // constructs that turn a user-supplied pattern into a denial-of-service vector.
            _ = new Regex(field.Pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            add(at, "The pattern is not a supported regular expression. " +
                    "Lookarounds, backreferences and atomic groups are not allowed.");
        }
    }

    /// <summary>
    /// Length and content rules shared by every label, English or Arabic. <see cref="MaxLabelLength"/>
    /// matches the width of the title column so a label always fits where the catalogue shows it.
    /// </summary>
    private static void ValidateLabelText(string text, string at, Action<string, string> add)
    {
        if (text.Length > MaxLabelLength)
        {
            add(at, $"A label may not exceed {MaxLabelLength} characters.");
        }
        else if (ContainsBidiControl(text))
        {
            add(at, "A label may not contain bidirectional override characters.");
        }
    }

    /// <summary>
    /// The Arabic half of a label pair. Required when publishing - a check an inspector cannot read in
    /// Arabic is not fit to deploy - and optional when reading, so versions published before the rule
    /// existed keep parsing.
    /// </summary>
    private static void ValidateArabicLabel(string? text, string at, bool required, Action<string, string> add)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (required)
            {
                add(at, "An Arabic label is required.");
            }

            return;
        }

        ValidateLabelText(text.Trim(), at, add);
    }

    /// <summary>
    /// U+202A-U+202E and U+2066-U+2069 reorder text without leaving a visible mark, so a label carrying
    /// one can read on screen as something other than what is stored. No Arabic label needs them.
    /// </summary>
    private static bool ContainsBidiControl(string text) =>
        text.Any(character => character is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069');

    private static CheckFieldSchema Normalise(CheckFieldSchema field) => field with
    {
        Code = (field.Code ?? string.Empty).Trim(),
        Label = (field.Label ?? string.Empty).Trim(),
        LabelAr = Blank(field.LabelAr),
        Options = field.Options?
            .Select(option => new CheckOptionSchema(
                (option.Value ?? string.Empty).Trim(),
                Blank(option.LabelEn),
                Blank(option.LabelAr)))
            .DistinctBy(option => option.Value, StringComparer.OrdinalIgnoreCase)
            .ToArray(),
        Pattern = string.IsNullOrWhiteSpace(field.Pattern) ? null : field.Pattern.Trim(),
        OptionsFrom = string.IsNullOrWhiteSpace(field.OptionsFrom) ? null : field.OptionsFrom.Trim(),
    };

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<CheckDefinitionSchema> Fail(string field, string message) =>
        Result<CheckDefinitionSchema>.Fail(AppError.Validation(field, message));
}

