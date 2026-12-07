using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The hand-written check schema. There is no JSON-schema library in the solution, so the seven data
/// types and the regular-expression guard are the whole defence and are tested here.
/// </summary>
public sealed class CheckDefinitionTests
{
    internal const string AllSevenTypes = """
        {
          "code": "SALARY",
          "title": "Salary certificate",
          "fields": [
            { "code": "employeeName", "label": "Employee name", "dataType": "text", "required": true, "maxLength": 200 },
            { "code": "basicSalary", "label": "Basic salary", "dataType": "number", "required": true, "min": 0, "max": 1000000 },
            { "code": "issueDate", "label": "Issue date", "dataType": "date", "required": false },
            { "code": "confirmed", "label": "Confirmed", "dataType": "boolean", "required": true },
            { "code": "contact", "label": "Contact email", "dataType": "email", "required": false },
            { "code": "grade", "label": "Grade", "dataType": "dropdown", "required": false, "options": ["A","B","C"] },
            { "code": "skills", "label": "Skills", "dataType": "multiselect", "required": false, "options": ["X","Y"] }
          ]
        }
        """;

    private static IReadOnlyDictionary<string, JsonElement> Values(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void All_seven_data_types_are_accepted()
    {
        var result = CheckDefinitionValidator.Parse(AllSevenTypes);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(7, result.Value.Fields.Count);
        Assert.Equal(
            ["text", "number", "date", "boolean", "email", "dropdown", "multiselect"],
            result.Value.Fields.Select(field => field.DataType).ToArray());
    }

    [Fact]
    public void An_eighth_data_type_is_rejected()
    {
        var result = CheckDefinitionValidator.Parse("""
            { "code": "X", "title": "X", "fields": [
                { "code": "a", "label": "A", "dataType": "file", "required": false } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("file", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void A_dropdown_without_options_is_rejected()
    {
        var result = CheckDefinitionValidator.Parse("""
            { "code": "X", "title": "X", "fields": [
                { "code": "a", "label": "A", "dataType": "dropdown", "required": false } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("needs at least one option", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void Duplicate_field_codes_are_rejected_case_insensitively()
    {
        var result = CheckDefinitionValidator.Parse("""
            { "code": "X", "title": "X", "fields": [
                { "code": "Name", "label": "Name", "dataType": "text" },
                { "code": "name", "label": "Name again", "dataType": "text" } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("declared twice", result.Error!.ValidationErrors!["fields[1]"][0]);
    }

    [Fact]
    public void A_pattern_that_needs_backtracking_is_rejected()
    {
        var result = CheckDefinitionValidator.Parse("""
            { "code": "X", "title": "X", "fields": [
                { "code": "a", "label": "A", "dataType": "text", "pattern": "^(?!x)[a-z]+$" } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("not a supported regular expression", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void A_safe_pattern_is_accepted()
    {
        var result = CheckDefinitionValidator.Parse("""
            { "code": "X", "title": "X", "fields": [
                { "code": "a", "label": "A", "dataType": "text", "pattern": "^[0-9]{10}$" } ] }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("^[0-9]{10}$", result.Value.Fields[0].Pattern);
    }

    [Fact]
    public void A_number_range_that_runs_backwards_is_rejected()
    {
        var result = CheckDefinitionValidator.Parse("""
            { "code": "X", "title": "X", "fields": [
                { "code": "a", "label": "A", "dataType": "number", "min": 10, "max": 1 } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("min cannot exceed max", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void An_oversized_body_is_rejected_before_it_is_parsed()
    {
        var filler = new string('x', CheckDefinitionValidator.MaxJsonBytes + 1);
        var result = CheckDefinitionValidator.Parse($$"""{"code":"X","title":"{{filler}}","fields":[]}""");

        Assert.True(result.IsFailure);
        Assert.Contains("may not exceed", result.Error!.ValidationErrors!["fields"][0]);
    }
}
