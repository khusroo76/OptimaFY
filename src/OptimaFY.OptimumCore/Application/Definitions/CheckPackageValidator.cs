using System.Text.Json;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Definitions;

/// <summary>
/// Structural validation of a package body, run once when a version is published. It cannot know whether
/// a member check exists - that is a catalogue question - so the catalogue runs the second half: unknown,
/// unpublished or retired members are refused there, which is what keeps a package from selling a check
/// nobody has published.
/// </summary>
public static class CheckPackageValidator
{
    public const int MaxChecks = 100;
    public const int MaxJsonBytes = 64 * 1024;
    public const int MaxLabelLength = 200;

    public static Result<CheckPackageSchema> ParseForPublish(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("checks", "A package body is required.");
        }

        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
        {
            return Fail("checks", $"A package body may not exceed {MaxJsonBytes} bytes.");
        }

        CheckPackageSchema? schema;

        try
        {
            schema = CheckPackageSchema.Parse(json);
        }
        catch (JsonException exception)
        {
            return Fail("checks", $"The body is not valid JSON: {exception.Message}");
        }

        if (schema is null)
        {
            return Fail("checks", "The body is not a JSON object.");
        }

        // The three gates the design names are answered with their own codes, so a client can tell
        // "you sold nothing", "you sold the same check twice" and "your optional check is free" apart
        // instead of reading a per-field message.
        if (schema.Checks is null || schema.Checks.Count == 0)
        {
            return Result<CheckPackageSchema>.Fail(ErrorCodes.PackageHasNoChecks,
                "A package must carry at least one check.");
        }

        var duplicate = schema.Checks
            .Where(member => member is not null)
            .GroupBy(member => (member.CheckCode ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicate is not null)
        {
            return Result<CheckPackageSchema>.Fail(ErrorCodes.DuplicateCheckInPackage,
                $"Check '{duplicate.Key}' is named twice in the package.");
        }

        var unpriced = schema.Checks
            .Where(member => member is not null && member.IsOptional && member.UnitCost is null)
            .Select(member => (member.CheckCode ?? string.Empty).Trim())
            .ToArray();

        if (unpriced.Length > 0)
        {
            return Result<CheckPackageSchema>.Fail(ErrorCodes.OptionalCheckNeedsPrice,
                $"Optional check(s) {string.Join(", ", unpriced)} must carry their own unit cost.");
        }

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
            Add("code", "A package code is required.");
        }
        else if (!CoreCheckPackage.IsValidCode(code))
        {
            Add("code", $"A package code holds up to {CoreCheckPackage.MaxPackageCodeLength} letters, " +
                        "digits, '_', '-' or '.'.");
        }

        if (string.IsNullOrWhiteSpace(schema.Title))
        {
            Add("title", "A title is required.");
        }
        else if (schema.Title.Trim().Length > MaxLabelLength)
        {
            Add("title", $"A title may not exceed {MaxLabelLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(schema.TitleAr))
        {
            Add("titleAr", "An Arabic title is required.");
        }

        if (schema.Price < 0)
        {
            Add("price", "A package price cannot be negative.");
        }

        var currency = (schema.Currency ?? string.Empty).Trim();

        if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            Add("currency", "A currency is a three-letter ISO 4217 code.");
        }

        ValidateMembers(schema.Checks, Add);

        if (errors.Count > 0)
        {
            return Result<CheckPackageSchema>.Fail(AppError.Validation(
                errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal)));
        }

        return Result<CheckPackageSchema>.Ok(schema with
        {
            Code = CoreCheckPackage.Normalize(code),
            Title = schema.Title.Trim(),
            TitleAr = schema.TitleAr!.Trim(),
            Currency = currency.ToUpperInvariant(),
            Checks = schema.Checks
                .Select(member => new CheckPackageMemberSchema(
                    CoreCheckPackage.Normalize(member.CheckCode), member.IsOptional, member.UnitCost))
                .ToArray(),
        });
    }

    private static void ValidateMembers(
        IReadOnlyList<CheckPackageMemberSchema>? members,
        Action<string, string> add)
    {
        if (members is null || members.Count == 0)
        {
            add("checks", "A package must carry at least one check.");
            return;
        }

        if (members.Count > MaxChecks)
        {
            add("checks", $"A package may not carry more than {MaxChecks} checks.");
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < members.Count; index++)
        {
            var member = members[index];
            var at = $"checks[{index}]";
            var memberCode = (member?.CheckCode ?? string.Empty).Trim();

            if (memberCode.Length == 0)
            {
                add(at, "A check code is required.");
                continue;
            }

            if (!seen.Add(memberCode))
            {
                add(at, $"Check '{memberCode}' is named twice in the package.");
            }

            if (member!.IsOptional && member.UnitCost is null)
            {
                add(at, $"Optional check '{memberCode}' must carry its own unit cost.");
            }

            if (member.UnitCost is < 0)
            {
                add(at, $"The unit cost of '{memberCode}' cannot be negative.");
            }
        }
    }

    private static Result<CheckPackageSchema> Fail(string field, string message) =>
        Result<CheckPackageSchema>.Fail(AppError.Validation(field, message));
}
