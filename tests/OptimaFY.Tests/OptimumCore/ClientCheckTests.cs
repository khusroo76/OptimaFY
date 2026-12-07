using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Check adoption and data validation. The rule under test is that a client is validated against its
/// own frozen copy - not the global catalogue - so adopting is what grants the right to submit.
/// </summary>
public sealed class ClientCheckTests
{
    private const string SalaryV1 = """
        { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
          { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true, "maxLength": 50 },
          { "code": "basicSalary", "label": "Basic salary", "labelAr": "الراتب الأساسي", "dataType": "number", "required": true, "min": 0, "max": 1000 },
          { "code": "grade", "label": "Grade", "labelAr": "الفئة", "dataType": "dropdown", "required": false, "options": ["A","B"] } ] }
        """;

    private const string SalaryV2 = """
        { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
          { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true, "maxLength": 50 },
          { "code": "basicSalary", "label": "Basic salary", "labelAr": "الراتب الأساسي", "dataType": "number", "required": true, "min": 0, "max": 1000 },
          { "code": "issueDate", "label": "Issue date", "labelAr": "تاريخ الإصدار", "dataType": "date", "required": true } ] }
        """;

    private static IReadOnlyDictionary<string, JsonElement> Values(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static async Task<Guid> PrepareAsync(OptimumCoreHarness harness, string json = SalaryV1)
    {
        var created = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .CreateAsync(new CreateCheckDefinitionRequest("SALARY", "Salary certificate", "Payroll check.", Family: "Employment")));

        await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .PublishAsync(created.Value.Id, new PublishCheckVersionRequest(json)));

        return created.Value.Id;
    }

    [Fact]
    public async Task Publishing_and_adopting_binds_version_one()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PrepareAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        var adopted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        Assert.True(adopted.IsSuccess, adopted.Error?.Message);
        Assert.Equal("SALARY", adopted.Value.CheckCode);
        Assert.Equal(1, adopted.Value.Version);
        Assert.False(adopted.Value.UpdateAvailable);
    }

    [Fact]
    public async Task A_duplicate_check_code_is_a_conflict()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await PrepareAsync(harness);

        var duplicate = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .CreateAsync(new CreateCheckDefinitionRequest("salary", "Salary again", "")));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.CheckCodeExists, duplicate.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(duplicate.Error.Code));
    }

    [Fact]
    public async Task Valid_data_comes_back_normalised()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PrepareAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        var validated = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .ValidateCheckAsync(client.Id, "SALARY", Values(
                """{ "employeeName": "  Noura  ", "basicSalary": 750.5, "grade": "a" }""")));

        Assert.True(validated.IsSuccess, validated.Error?.Message);
        Assert.Equal("Noura", validated.Value.Values["employeeName"]);
        Assert.Equal("750.5", validated.Value.Values["basicSalary"]);
        Assert.Equal("a", validated.Value.Values["grade"]);
    }

    [Fact]
    public async Task Missing_required_invalid_range_and_unknown_fields_are_reported_per_field()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PrepareAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        var validated = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .ValidateCheckAsync(client.Id, "SALARY", Values(
                """{ "employeeName": "", "basicSalary": 5000, "surprise": "x" }""")));

        Assert.True(validated.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, validated.Error!.Code);

        var errors = validated.Error.ValidationErrors!;
        Assert.Contains("employeeName", errors.Keys);
        Assert.Contains("basicSalary", errors.Keys);
        Assert.Contains("surprise", errors.Keys);
    }

    [Fact]
    public async Task A_check_the_client_has_not_adopted_cannot_be_validated()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await PrepareAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        var validated = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .ValidateCheckAsync(client.Id, "SALARY",
                Values("""{ "employeeName": "Noura", "basicSalary": 1 }""")));

        Assert.True(validated.IsFailure);
        Assert.Equal(ErrorCodes.CheckNotConfigured, validated.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(validated.Error.Code));
    }

    [Fact]
    public async Task A_new_check_version_flips_update_available_and_migrates_on_demand()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PrepareAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .PublishAsync(checkId, new PublishCheckVersionRequest(SalaryV2)));

        var before = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: false));

        Assert.True(before.Value.Checks[0].UpdateAvailable);
        Assert.Equal(1, before.Value.Checks[0].Version);

        var migrated = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        Assert.Equal(2, migrated.Value.Version);
        Assert.False(migrated.Value.UpdateAvailable);

        // The v2 schema requires issueDate, which the v1 copy never asked for.
        var validated = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .ValidateCheckAsync(client.Id, "SALARY",
                Values("""{ "employeeName": "Noura", "basicSalary": 1 }""")));

        Assert.True(validated.IsFailure);
        Assert.Contains("issueDate", validated.Error!.ValidationErrors!.Keys);
    }

    [Fact]
    public async Task Retiring_a_check_removes_it_from_the_active_configuration()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PrepareAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        var retired = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .RetireCheckAsync(client.Id, "SALARY"));

        Assert.True(retired.IsSuccess, retired.Error?.Message);

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: true));

        Assert.Empty(configuration.Value.Checks);
        Assert.Contains(configuration.Value.History, entry => entry.ChangeType == "Retired");

        var again = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .RetireCheckAsync(client.Id, "SALARY"));

        Assert.True(again.IsFailure);
        Assert.Equal(ErrorCodes.CheckNotConfigured, again.Error!.Code);
    }
}
