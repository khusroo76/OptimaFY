using System.Globalization;
using System.Text;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.Core.Domain.Identity;

/// <summary>Which ICAO 9303 layout the machine-readable zone follows.</summary>
public enum MrzFormat
{
    /// <summary>TD1: three lines of 30 characters (identity cards, residence permits).</summary>
    Td1,

    /// <summary>TD2: two lines of 36 characters (older identity cards).</summary>
    Td2,

    /// <summary>TD3: two lines of 44 characters (passports).</summary>
    Td3,
}

/// <summary>
/// The fields a travel document's machine-readable zone carries, already check-digit verified. Names are
/// the MRZ's own transliterated form; the applicant form is what the person typed, and the two are only
/// compared to raise a warning, never to refuse a registration on spelling.
/// </summary>
public sealed record PassportMrzData(
    MrzFormat Format,
    string DocumentNumber,
    string? PersonalNumber,
    string Nationality,
    DateOnly DateOfBirth,
    string? Sex,
    DateOnly ExpiryDate,
    string Surname,
    string GivenNames,
    bool CheckDigitsValid,
    IReadOnlyList<string> FailedCheckDigits,
    IReadOnlyList<string> Lines)
{
    /// <summary>Given names then surname - the order the applicant form prints.</summary>
    public string FullName => string.Join(' ', new[] { GivenNames, Surname }.Where(part => part.Length > 0));

    /// <summary>True when the document's own expiry date is before <paramref name="on"/>.</summary>
    public bool IsExpired(DateOnly on) => ExpiryDate < on;
}

/// <summary>
/// Reads the ICAO 9303 machine-readable zone from text. The parser is pure: OCR (or a client that already
/// read the zone) hands it the text and it decides the layout, extracts the fields and verifies every check
/// digit, because a silently mis-read expiry date is worse than a refusal.
/// </summary>
public static class PassportMrz
{
    private const int Td1LineLength = 30;
    private const int Td2LineLength = 36;
    private const int Td3LineLength = 44;

    public static Result<PassportMrzData> Parse(string? text)
    {
        var lines = ExtractLines(text);

        if (lines.Length == 0)
        {
            return Unreadable();
        }

        if (lines.Length >= 3
            && lines[0].Length == Td1LineLength
            && lines[1].Length == Td1LineLength
            && lines[2].Length == Td1LineLength)
        {
            return ParseTd1(lines);
        }

        if (lines.Length >= 2
            && lines[0].Length == Td3LineLength
            && lines[1].Length == Td3LineLength)
        {
            return ParseTd3(lines);
        }

        if (lines.Length >= 2
            && lines[0].Length == Td2LineLength
            && lines[1].Length == Td2LineLength)
        {
            return ParseTd2(lines);
        }

        return Unreadable();
    }

    /// <summary>
    /// Normalises whatever OCR produced into candidate zone lines: upper case, OCR look-alikes folded onto
    /// '&lt;', whitespace inside a line dropped and anything outside the MRZ alphabet removed. A zone welded
    /// onto one line is chunked at the length its total implies.
    /// </summary>
    private static string[] ExtractLines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var lines = new List<string>();

        foreach (var raw in text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            var cleaned = Clean(raw);

            if (cleaned.Length is Td1LineLength or Td2LineLength or Td3LineLength)
            {
                lines.Add(cleaned);
            }
        }

        if (lines.Count > 0)
        {
            return lines.ToArray();
        }

        var joined = Clean(text);
        var length = joined.Length is > 0 && joined.Length % Td3LineLength == 0
            ? Td3LineLength
            : joined.Length is > 0 && joined.Length % Td2LineLength == 0
                ? Td2LineLength
                : joined.Length is > 0 && joined.Length % Td1LineLength == 0
                    ? Td1LineLength
                    : 0;

        if (length == 0)
        {
            return [];
        }

        for (var offset = 0; offset < joined.Length; offset += length)
        {
            lines.Add(joined.Substring(offset, length));
        }

        return lines.ToArray();
    }

    private static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);

        foreach (var character in value.ToUpperInvariant())
        {
            if (character is ' ' or '\t')
            {
                continue;
            }

            if (character is '«' or '‹' or '〈' or '>' or '^')
            {
                builder.Append('<');
                continue;
            }

            if (character is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '<')
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static Result<PassportMrzData> ParseTd3(string[] lines)
    {
        var first = lines[0];
        var second = lines[1];

        if (first[0] != 'P')
        {
            return Invalid("The first line is not a passport zone (expected 'P').");
        }

        var failures = new List<string>();

        Verify("documentNumber", second[..9], second[9], failures);
        Verify("dateOfBirth", second[13..19], second[19], failures);
        Verify("expiryDate", second[21..27], second[27], failures);
        Verify("personalNumber", second[28..42], second[42], failures);
        // The composite check covers the number, the dates and the personal number with their own check digits;
        // nationality and sex are outside it (ICAO 9303 TD3).
        Verify("composite", second[..10] + second[13..20] + second[21..43], second[43], failures);

        if (!TryDate(second[13..19], birth: true, out var dateOfBirth)
            || !TryDate(second[21..27], birth: false, out var expiry))
        {
            return Invalid("The zone carries a date that is not a real calendar date.");
        }

        if (failures.Count > 0)
        {
            return CheckDigitFailure(failures);
        }

        var (surname, givenNames) = Names(first[5..]);

        return Result<PassportMrzData>.Ok(new PassportMrzData(
            MrzFormat.Td3,
            Tidy(second[..9]),
            Optional(second[28..42]),
            Tidy(second[10..13]),
            dateOfBirth,
            SexOf(second[20]),
            expiry,
            surname,
            givenNames,
            CheckDigitsValid: true,
            failures,
            [first, second]));
    }

    private static Result<PassportMrzData> ParseTd2(string[] lines)
    {
        var first = lines[0];
        var second = lines[1];

        if (first[0] is not ('I' or 'A' or 'C'))
        {
            return Invalid("The first line is not an identity-card zone (expected 'I', 'A' or 'C').");
        }

        var failures = new List<string>();

        Verify("documentNumber", second[..9], second[9], failures);
        Verify("dateOfBirth", second[13..19], second[19], failures);
        Verify("expiryDate", second[21..27], second[27], failures);
        // As in TD3, nationality and sex sit outside the composite check (ICAO 9303 TD2).
        Verify("composite", second[..10] + second[13..20] + second[21..35], second[35], failures);

        if (!TryDate(second[13..19], birth: true, out var dateOfBirth)
            || !TryDate(second[21..27], birth: false, out var expiry))
        {
            return Invalid("The zone carries a date that is not a real calendar date.");
        }

        if (failures.Count > 0)
        {
            return CheckDigitFailure(failures);
        }

        var (surname, givenNames) = Names(first[5..]);

        return Result<PassportMrzData>.Ok(new PassportMrzData(
            MrzFormat.Td2,
            Tidy(second[..9]),
            Optional(second[28..35]),
            Tidy(second[10..13]),
            dateOfBirth,
            SexOf(second[20]),
            expiry,
            surname,
            givenNames,
            CheckDigitsValid: true,
            failures,
            [first, second]));
    }

    private static Result<PassportMrzData> ParseTd1(string[] lines)
    {
        var first = lines[0];
        var second = lines[1];
        var third = lines[2];

        if (first[0] is not ('I' or 'A' or 'C'))
        {
            return Invalid("The first line is not an identity-card zone (expected 'I', 'A' or 'C').");
        }

        var failures = new List<string>();

        Verify("documentNumber", first[5..14], first[14], failures);
        Verify("dateOfBirth", second[0..6], second[6], failures);
        Verify("expiryDate", second[8..14], second[14], failures);
        Verify("composite", first[5..30] + second[0..7] + second[8..15] + second[18..29], second[29], failures);

        if (!TryDate(second[0..6], birth: true, out var dateOfBirth)
            || !TryDate(second[8..14], birth: false, out var expiry))
        {
            return Invalid("The zone carries a date that is not a real calendar date.");
        }

        if (failures.Count > 0)
        {
            return CheckDigitFailure(failures);
        }

        var (surname, givenNames) = Names(third);

        return Result<PassportMrzData>.Ok(new PassportMrzData(
            MrzFormat.Td1,
            Tidy(first[5..14]),
            Optional(first[15..30]),
            Tidy(second[15..18]),
            dateOfBirth,
            SexOf(second[7]),
            expiry,
            surname,
            givenNames,
            CheckDigitsValid: true,
            failures,
            [first, second, third]));
    }

    /// <summary>The ICAO 7-3-1 weighting; '&lt;' counts as zero and letters as 10-35.</summary>
    public static int CheckDigit(string value)
    {
        var sum = 0;

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            var number = character switch
            {
                '<' => 0,
                >= '0' and <= '9' => character - '0',
                >= 'A' and <= 'Z' => character - 'A' + 10,
                _ => 0,
            };

            sum += number * ((index % 3) switch { 0 => 7, 1 => 3, _ => 1 });
        }

        return sum % 10;
    }

    private static void Verify(string field, string value, char check, List<string> failures)
    {
        var expected = CheckDigit(value);

        if (check == '<')
        {
            if (expected != 0)
            {
                failures.Add(field);
            }

            return;
        }

        if (!char.IsAsciiDigit(check) || expected != check - '0')
        {
            failures.Add(field);
        }
    }

    /// <summary>
    /// YYMMDD to a date. A birth date pivots on the current year's last two digits (so 1998 and 2024 both
    /// read correctly); an expiry date is always 20YY, because a document valid in 1926 is not a document
    /// anyone is scanning.
    /// </summary>
    private static bool TryDate(string value, bool birth, out DateOnly date)
    {
        date = default;

        if (value.Length != 6 || value.Any(character => !char.IsAsciiDigit(character)))
        {
            return false;
        }

        var year = int.Parse(value[..2], CultureInfo.InvariantCulture);
        var century = birth
            ? (year <= DateTime.UtcNow.Year % 100 ? 2000 : 1900)
            : 2000;

        try
        {
            date = new DateOnly(
                century + year,
                int.Parse(value[2..4], CultureInfo.InvariantCulture),
                int.Parse(value[4..6], CultureInfo.InvariantCulture));

            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static string? SexOf(char value) => value switch
    {
        'M' => "M",
        'F' => "F",
        _ => null,
    };

    /// <summary><c>SURNAME&lt;&lt;GIVEN&lt;NAMES</c>; a single '&lt;' is a space inside a name.</summary>
    private static (string Surname, string GivenNames) Names(string field)
    {
        var cleaned = field.TrimEnd('<');
        var separator = cleaned.IndexOf("<<", StringComparison.Ordinal);

        if (separator < 0)
        {
            return (Tidy(cleaned), string.Empty);
        }

        return (Tidy(cleaned[..separator]), Tidy(cleaned[(separator + 2)..]));
    }

    private static string Tidy(string value) =>
        string.Join(' ', value.Split('<', StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static string? Optional(string value)
    {
        var tidy = Tidy(value);

        return tidy.Length == 0 ? null : tidy;
    }

    private static Result<PassportMrzData> Unreadable() =>
        Result<PassportMrzData>.Fail(ErrorCodes.MrzUnreadable,
            "No machine-readable zone (2 x 44, 2 x 36 or 3 x 30 characters) was found in the payload.");

    private static Result<PassportMrzData> Invalid(string message) =>
        Result<PassportMrzData>.Fail(ErrorCodes.MrzInvalid, message);

    private static Result<PassportMrzData> CheckDigitFailure(IReadOnlyList<string> failures) =>
        Result<PassportMrzData>.Fail(ErrorCodes.MrzInvalid,
            $"The machine-readable zone failed its check digit(s): {string.Join(", ", failures)}.");
}
