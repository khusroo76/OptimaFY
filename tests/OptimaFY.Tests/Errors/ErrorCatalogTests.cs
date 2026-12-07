using System.Reflection;
using OptimaFY.Core.Common.Errors;
using Xunit;

namespace OptimaFY.Tests.Errors;

/// <summary>
/// The error catalogue is documentation that cannot rot: every code the platform can answer with is
/// described once, and a new constant without a description fails this test rather than reaching a
/// support engineer as a bare token.
/// </summary>
public sealed class ErrorCatalogTests
{
    private static string[] Constants() => typeof(ErrorCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => (string)field.GetRawConstantValue()!)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(code => code, StringComparer.Ordinal)
        .ToArray();

    [Fact]
    public void Every_error_code_is_catalogued()
    {
        var missing = Constants()
            .Where(code => ErrorCatalog.Find(code) is null)
            .ToArray();

        Assert.True(missing.Length == 0,
            $"Uncatalogued error code(s): {string.Join(", ", missing)}. Add them to ErrorCatalog.");
    }

    [Fact]
    public void The_catalogue_describes_no_code_the_platform_cannot_answer_with()
    {
        var constants = Constants().ToHashSet(StringComparer.Ordinal);

        var stray = ErrorCatalog.All
            .Where(info => !constants.Contains(info.Code))
            .Select(info => info.Code)
            .ToArray();

        Assert.True(stray.Length == 0,
            $"ErrorCatalog describes unknown code(s): {string.Join(", ", stray)}.");
    }

    [Fact]
    public void Codes_are_unique_and_every_entry_has_a_title_and_a_meaning()
    {
        Assert.Equal(ErrorCatalog.All.Count, ErrorCatalog.All.Select(info => info.Code).Distinct().Count());

        Assert.All(ErrorCatalog.All, info =>
        {
            Assert.False(string.IsNullOrWhiteSpace(info.Title));
            Assert.False(string.IsNullOrWhiteSpace(info.Meaning));
        });
    }

    [Fact]
    public void Describe_answers_a_readable_line_and_never_throws_for_an_unknown_code()
    {
        Assert.Equal(
            "Check family missing (check_family_missing)",
            ErrorCatalog.Describe(ErrorCodes.CheckFamilyMissing));

        Assert.StartsWith("Uncatalogued error", ErrorCatalog.Describe("something_new"));
        Assert.Null(ErrorCatalog.Find(null));
    }
}
