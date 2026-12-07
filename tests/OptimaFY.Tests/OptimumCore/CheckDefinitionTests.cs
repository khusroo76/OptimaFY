using System.Text.Json;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Definitions;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The hand-written check schema. There is no JSON-schema library in the solution, so the seven data
/// types, the rule that every label exists in both languages, and the regular-expression guard are the
/// whole defence - and all three are tested here.
/// </summary>
public sealed class CheckDefinitionTests
{
    /// <summary>
    /// The canonical example: every data type, both labels on everything, and both option shapes
    /// (translated objects on <c>grade</c>, bare strings on <c>skills</c>).
    /// </summary>
    internal const string AllSevenTypes = """
        {
          "code": "SALARY",
          "title": "Salary certificate",
          "titleAr": "شهادة الراتب",
          "fields": [
            { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true, "maxLength": 200 },
            { "code": "basicSalary", "label": "Basic salary", "labelAr": "الراتب الأساسي", "dataType": "number", "required": true, "min": 0, "max": 1000000 },
            { "code": "issueDate", "label": "Issue date", "labelAr": "تاريخ الإصدار", "dataType": "date", "required": false },
            { "code": "confirmed", "label": "Confirmed", "labelAr": "مؤكد", "dataType": "boolean", "required": true },
            { "code": "contact", "label": "Contact email", "labelAr": "البريد الإلكتروني", "dataType": "email", "required": false },
            { "code": "grade", "label": "Grade", "labelAr": "الفئة", "dataType": "dropdown", "required": false,
              "options": [
                { "value": "A", "labelEn": "Grade A", "labelAr": "الفئة أ" },
                { "value": "B", "labelAr": "الفئة ب" },
                "C"
              ] },
            { "code": "skills", "label": "Skills", "labelAr": "المهارات", "dataType": "multiselect", "required": false, "options": ["X","Y"] }
          ]
        }
        """;

    /// <summary>
    /// A body authored before Arabic labels were required. A published version is immutable, so this
    /// document must still be readable forever - that is what <c>ParseStored</c> exists for.
    /// </summary>
    internal const string EnglishOnly = """
        {
          "code": "SALARY",
          "title": "Salary certificate",
          "fields": [
            { "code": "employeeName", "label": "Employee name", "dataType": "text", "required": true, "maxLength": 200 },
            { "code": "grade", "label": "Grade", "dataType": "dropdown", "required": false, "options": ["A","B"] }
          ]
        }
        """;

    private static IReadOnlyDictionary<string, JsonElement> Values(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void All_seven_data_types_are_accepted()
    {
        var result = CheckDefinitionValidator.ParseForPublish(AllSevenTypes);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(7, result.Value.Fields.Count);
        Assert.Equal(
            ["text", "number", "date", "boolean", "email", "dropdown", "multiselect"],
            result.Value.Fields.Select(field => field.DataType).ToArray());
    }

    [Fact]
    public void Both_labels_are_kept_on_the_title_and_on_every_field()
    {
        var result = CheckDefinitionValidator.ParseForPublish(AllSevenTypes);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("شهادة الراتب", result.Value.TitleAr);
        Assert.Equal("اسم الموظف", result.Value.Fields[0].LabelAr);
        Assert.All(result.Value.Fields, field => Assert.False(string.IsNullOrWhiteSpace(field.LabelAr)));
    }

    [Fact]
    public void An_english_only_body_cannot_be_published()
    {
        var result = CheckDefinitionValidator.ParseForPublish(EnglishOnly);

        Assert.True(result.IsFailure);

        var errors = result.Error!.ValidationErrors!;
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error.Code);
        Assert.Equal("An Arabic label is required.", errors["titleAr"][0]);
        Assert.Equal("An Arabic label is required.", errors["fields[0]"][0]);
    }

    [Fact]
    public void An_english_only_copy_still_reads_as_a_stored_document()
    {
        var result = CheckDefinitionValidator.ParseStored(EnglishOnly);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Null(result.Value.TitleAr);
        Assert.Null(result.Value.Fields[0].LabelAr);
        Assert.Equal("A", result.Value.Fields[1].Options![0].Value);
    }

    [Fact]
    public void The_canonical_form_carries_arabic_and_keeps_value_only_options_compact()
    {
        var result = CheckDefinitionValidator.ParseForPublish(AllSevenTypes);

        Assert.True(result.IsSuccess, result.Error?.Message);

        var canonical = result.Value.ToCanonicalJson();

        Assert.Contains("\"titleAr\":\"شهادة الراتب\"", canonical);
        Assert.Contains("\"labelAr\":\"اسم الموظف\"", canonical);

        // An option that was not translated is still written as a bare string, so a definition that
        // needs no translation keeps exactly the JSON - and the fingerprint - it had before.
        Assert.Contains("\"options\":[\"X\",\"Y\"]", canonical);
        Assert.Contains("{\"value\":\"A\",\"labelEn\":\"Grade A\",\"labelAr\":\"الفئة أ\"}", canonical);
        Assert.Contains("{\"value\":\"B\",\"labelAr\":\"الفئة ب\"}", canonical);

        // Nulls are omitted, so an absent label is absent rather than "labelAr": null.
        Assert.DoesNotContain("null", canonical);
        Assert.DoesNotContain("  ", canonical);
    }

    [Fact]
    public void A_bidi_override_in_a_label_is_rejected()
    {
        var disguised = "اسم" + '\u202E' + "hidden";

        var result = CheckDefinitionValidator.ParseForPublish($$"""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "{{disguised}}", "dataType": "text" } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal(
            "A label may not contain bidirectional override characters.",
            result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void Option_values_are_unique_case_insensitively()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "dropdown",
                  "options": [ { "value": "A", "labelAr": "أ" }, { "value": "a" } ] } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("declared twice", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void An_option_without_an_arabic_label_falls_back_to_english_then_to_its_value()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "dropdown",
                  "options": [ { "value": "g", "labelEn": "  Gold  " }, "silver" ] } ] }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);

        var gold = result.Value.Fields[0].Options![0];
        Assert.Equal("Gold", gold.LabelEn);
        Assert.Null(gold.LabelAr);
        Assert.Equal("Gold", gold.DisplayAr());

        var silver = result.Value.Fields[0].Options![1];
        Assert.False(silver.IsLabelled);
        Assert.Equal("silver", silver.DisplayAr());
    }

    [Fact]
    public void Submitted_data_is_matched_on_the_option_value_never_on_its_label()
    {
        var schema = CheckDefinitionValidator.ParseForPublish(AllSevenTypes).Value;

        var byValue = CheckDataValidator.Validate(schema, Values(
            """{ "employeeName": "Noura", "basicSalary": 700, "confirmed": true, "grade": "A" }"""));

        Assert.True(byValue.IsSuccess, byValue.Error?.Message);
        Assert.Equal("A", byValue.Value["grade"]);

        var byLabel = CheckDataValidator.Validate(schema, Values(
            """{ "employeeName": "Noura", "basicSalary": 700, "confirmed": true, "grade": "الفئة أ" }"""));

        Assert.True(byLabel.IsFailure);
        Assert.Contains("is not an option", byLabel.Error!.ValidationErrors!["grade"][0]);
    }

    [Fact]
    public void An_eighth_data_type_is_rejected()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "file", "required": false } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("file", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void A_dropdown_without_options_is_rejected()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "dropdown", "required": false } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("needs at least one option", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void Duplicate_field_codes_are_rejected_case_insensitively()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "Name", "label": "Name", "labelAr": "الاسم", "dataType": "text" },
                { "code": "name", "label": "Name again", "labelAr": "الاسم مرة أخرى", "dataType": "text" } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("declared twice", result.Error!.ValidationErrors!["fields[1]"][0]);
    }

    [Fact]
    public void A_pattern_that_needs_backtracking_is_rejected()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "text", "pattern": "^(?!x)[a-z]+$" } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("not a supported regular expression", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void A_safe_pattern_is_accepted()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "text", "pattern": "^[0-9]{10}$" } ] }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("^[0-9]{10}$", result.Value.Fields[0].Pattern);
    }

    [Fact]
    public void A_number_range_that_runs_backwards_is_rejected()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "number", "min": 10, "max": 1 } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("min cannot exceed max", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void Options_are_rejected_on_a_type_that_has_none()
    {
        var result = CheckDefinitionValidator.ParseForPublish("""
            { "code": "X", "title": "X", "titleAr": "أ", "fields": [
                { "code": "a", "label": "A", "labelAr": "أ", "dataType": "text", "options": ["A"] } ] }
            """);

        Assert.True(result.IsFailure);
        Assert.Contains("does not accept options", result.Error!.ValidationErrors!["fields[0]"][0]);
    }

    [Fact]
    public void An_oversized_body_is_rejected_before_it_is_parsed()
    {
        var filler = new string('x', CheckDefinitionValidator.MaxJsonBytes + 1);
        var result = CheckDefinitionValidator.ParseForPublish($$"""{"code":"X","title":"{{filler}}","fields":[]}""");

        Assert.True(result.IsFailure);
        Assert.Contains("may not exceed", result.Error!.ValidationErrors!["fields"][0]);
    }
}
