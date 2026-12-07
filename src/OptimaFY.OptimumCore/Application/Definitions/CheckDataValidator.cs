using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application.Definitions;

/// <summary>
/// Runtime validation of submitted check data against a <em>client's</em> frozen copy of a definition.
/// It reads only the parsed schema, so it never touches the global catalogue: a client cannot be
/// validated against a version it has not adopted.
/// <para>
/// The output is the normalised value map the caller stores - every value becomes a string, so the
/// downstream spoke contract does not have to model seven CLR types.
/// </para>
/// </summary>
public static class CheckDataValidator
{
    public const int MaxValueLength = 4000;

    public static Result<IReadOnlyDictionary<string, string>> Validate(
        CheckDefinitionSchema schema,
        IReadOnlyDictionary<string, JsonElement>? values)
    {
        values ??= new Dictionary<string, JsonElement>();

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var normalised = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var byCode = schema.Fields.ToDictionary(
            field => field.Code, field => field, StringComparer.OrdinalIgnoreCase);

        foreach (var key in values.Keys)
        {
            if (!byCode.ContainsKey(key))
            {
                errors[key] = [$"'{key}' is not a field of check '{schema.Code}'."];
            }
        }

        foreach (var field in schema.Fields)
        {
            if (!values.TryGetValue(field.Code, out var element)
                || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                if (field.Required)
                {
                    errors[field.Code] = [$"{field.Label} is required."];
                }

                continue;
            }

            var message = FieldError(field, element, out var value);

            if (message is not null)
            {
                errors[field.Code] = [message];
                continue;
            }

            normalised[field.Code] = value!;
        }

        return errors.Count > 0
            ? Result<IReadOnlyDictionary<string, string>>.Fail(AppError.Validation(errors))
            : Result<IReadOnlyDictionary<string, string>>.Ok(normalised);
    }

    /// <summary>Null when the value is acceptable; the message otherwise. <paramref name="value"/> is the stored form.</summary>
    private static string? FieldError(CheckFieldSchema field, JsonElement element, out string? value)
    {
        value = null;

        switch (field.DataType)
        {
            case CheckFieldTypes.Boolean:
                return element.ValueKind switch
                {
                    JsonValueKind.True => Accept(out value, "true"),
                    JsonValueKind.False => Accept(out value, "false"),
                    _ => $"{field.Label} must be true or false.",
                };

            case CheckFieldTypes.Number:
            {
                if (element.ValueKind != JsonValueKind.Number || !element.TryGetDecimal(out var number))
                {
                    return $"{field.Label} must be a number.";
                }

                if (field.Min is { } floor && number < floor)
                {
                    return $"{field.Label} must be at least {floor.ToString(CultureInfo.InvariantCulture)}.";
                }

                if (field.Max is { } ceiling && number > ceiling)
                {
                    return $"{field.Label} must be at most {ceiling.ToString(CultureInfo.InvariantCulture)}.";
                }

                return Accept(out value, number.ToString(CultureInfo.InvariantCulture));
            }

            case CheckFieldTypes.MultiSelect:
            {
                if (element.ValueKind != JsonValueKind.Array)
                {
                    return $"{field.Label} must be a list of values.";
                }

                var chosen = new List<string>();

                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        return $"{field.Label} must be a list of values.";
                    }

                    var option = (item.GetString() ?? string.Empty).Trim();

                    if (!IsOption(field, option))
                    {
                        return $"'{option}' is not an option of {field.Label}.";
                    }

                    chosen.Add(option);
                }

                return Accept(out value, string.Join("|", chosen.Distinct(StringComparer.OrdinalIgnoreCase)));
            }

            default:
                return element.ValueKind != JsonValueKind.String
                    ? $"{field.Label} must be text."
                    : StringError(field, (element.GetString() ?? string.Empty).Trim(), out value);
        }
    }

    private static string? StringError(CheckFieldSchema field, string text, out string? value)
    {
        value = null;

        if (text.Length > MaxValueLength)
        {
            return $"{field.Label} may not exceed {MaxValueLength} characters.";
        }

        if (field.Required && text.Length == 0)
        {
            return $"{field.Label} is required.";
        }

        if (field.MinLength is { } min && text.Length < min)
        {
            return $"{field.Label} must be at least {min} characters.";
        }

        if (field.MaxLength is { } max && text.Length > max)
        {
            return $"{field.Label} may not exceed {max} characters.";
        }

        if (field.DataType == CheckFieldTypes.Email && text.Length > 0 && !MailAddress.TryCreate(text, out _))
        {
            return $"{field.Label} must be a valid email address.";
        }

        if (field.DataType == CheckFieldTypes.Date && text.Length > 0
            && !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            return $"{field.Label} must be an ISO-8601 date.";
        }

        if (field.DataType == CheckFieldTypes.Dropdown && text.Length > 0 && !IsOption(field, text))
        {
            return $"'{text}' is not an option of {field.Label}.";
        }

        if (!string.IsNullOrEmpty(field.Pattern) && text.Length > 0)
        {
            try
            {
                var pattern = new Regex(
                    field.Pattern,
                    RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
                    CheckDefinitionValidator.MatchTimeout);

                if (!pattern.IsMatch(text))
                {
                    return $"{field.Label} does not match the expected format.";
                }
            }
            catch (ArgumentException)
            {
                // A published version cannot carry an uncompilable pattern (publish validates it),
                // so this is a data-integrity alarm, not a user error.
                return $"{field.Label} is configured with an unusable pattern.";
            }
        }

        return Accept(out value, text);
    }

    /// <summary>
    /// Options are matched on their <see cref="CheckOptionSchema.Value"/>, never on a label: the
    /// translated text a user sees must not be what is submitted, or a display change would invalidate
    /// every stored submission.
    /// </summary>
    private static bool IsOption(CheckFieldSchema field, string value) =>
        field.Options is not null
        && field.Options.Any(option => string.Equals(option.Value, value, StringComparison.OrdinalIgnoreCase));

    private static string? Accept(out string? value, string text)
    {
        value = text;

        return null;
    }
}
