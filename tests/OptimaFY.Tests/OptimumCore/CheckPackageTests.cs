using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Domain;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The 1..N pipeline below the definitions: families as a publish gate, packages as the sold unit with
/// their optional-member prices, client-scoped keywords, and the resolve CaseEngine calls before it starts
/// a case. Every refusal here is a case that never runs with the wrong checks.
/// </summary>
public sealed class CheckPackageTests
{
    private const string LifecycleId = "optimafy-case-lifecycle";

    private const string Salary = """
        { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
          { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true } ] }
        """;

    private const string Degree = """
        { "code": "DEGREE", "title": "Degree attestation", "titleAr": "تصديق الشهادة", "fields": [
          { "code": "university", "label": "University", "labelAr": "الجامعة", "dataType": "text", "required": true } ] }
        """;

    private const string StandardPackage = """
        { "code": "PACK_STD", "title": "Standard pack", "titleAr": "الحزمة القياسية",
          "price": 500, "currency": "SAR",
          "checks": [
            { "checkCode": "SALARY" },
            { "checkCode": "DEGREE", "isOptional": true, "unitCost": 150 } ] }
        """;

    private static async Task<Guid> PublishCheckAsync(
        OptimumCoreHarness harness,
        string code,
        string json,
        string? family)
    {
        var created = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .CreateAsync(new CreateCheckDefinitionRequest(
                code, code, "Check.", Family: family)));

        Assert.True(created.IsSuccess, created.Error?.Message);

        var published = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .PublishAsync(created.Value.Id, new PublishCheckVersionRequest(json)));

        Assert.True(published.IsSuccess, published.Error?.Message);

        return created.Value.Id;
    }

    private static async Task<Guid> PublishPackageAsync(
        OptimumCoreHarness harness,
        string json = StandardPackage)
    {
        var created = await harness.WriteAsync(services => services
            .GetRequiredService<CheckPackageCatalog>()
            .CreateAsync(new CreateCheckPackageRequest("PACK_STD", "Standard pack", "Two checks.")));

        Assert.True(created.IsSuccess, created.Error?.Message);

        var published = await harness.WriteAsync(services => services
            .GetRequiredService<CheckPackageCatalog>()
            .PublishAsync(created.Value.Id, new PublishCheckPackageVersionRequest(json)));

        Assert.True(published.IsSuccess, published.Error?.Message);

        return created.Value.Id;
    }

    private static Task<Result<CheckPackageVersionResponse>> PublishPackageBodyAsync(
        OptimumCoreHarness harness,
        Guid packageId,
        string json) => harness.WriteAsync(services => services
        .GetRequiredService<CheckPackageCatalog>()
        .PublishAsync(packageId, new PublishCheckPackageVersionRequest(json)));

    /// <summary>A client that can actually receive a case: a workflow, a package and its checks.</summary>
    private static async Task<Client> ReadyClientAsync(
        OptimumCoreHarness harness,
        string clientCode = "ACME")
    {
        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest(LifecycleId, "Case lifecycle", "Lifecycle.")));

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync(LifecycleId, new PublishWorkflowVersionRequest(WorkflowDefinitionCatalogTests.SequenceOnly)));

        await PublishCheckAsync(harness, "SALARY", Salary, "Employment");
        await PublishCheckAsync(harness, "DEGREE", Degree, "Education");
        var packageId = await PublishPackageAsync(harness);

        var client = await harness.CreateClientAsync(clientCode);

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(LifecycleId)));

        var adopted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptPackageAsync(client.Id, new AdoptPackageRequest(packageId)));

        Assert.True(adopted.IsSuccess, adopted.Error?.Message);

        return client;
    }

    [Fact]
    public async Task A_check_without_a_family_cannot_be_published()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var created = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .CreateAsync(new CreateCheckDefinitionRequest("SALARY", "Salary", "Payroll.")));

        var published = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .PublishAsync(created.Value.Id, new PublishCheckVersionRequest(Salary)));

        Assert.True(published.IsFailure);
        Assert.Equal(ErrorCodes.CheckFamilyMissing, published.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(published.Error.Code));
    }

    [Fact]
    public async Task The_family_travels_from_the_catalogue_into_the_client_copy_and_its_snapshot()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PublishCheckAsync(harness, "DEGREE", Degree, "Education");
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: false));

        Assert.Equal("Education", configuration.Value.Checks[0].Family);

        var snapshot = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetConfigurationForClientCodeAsync("ACME"));

        Assert.True(snapshot.IsSuccess, snapshot.Error?.Message);
        Assert.Equal("Education", snapshot.Value.Checks[0].Family);
        Assert.Null(snapshot.Value.Package);
    }

    [Fact]
    public async Task A_package_without_checks_a_duplicate_or_a_free_optional_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await PublishCheckAsync(harness, "SALARY", Salary, "Employment");

        var created = await harness.WriteAsync(services => services
            .GetRequiredService<CheckPackageCatalog>()
            .CreateAsync(new CreateCheckPackageRequest("PACK_STD", "Standard pack", "Two checks.")));

        var empty = await PublishPackageBodyAsync(harness, created.Value.Id, """
            { "code": "PACK_STD", "title": "Standard", "titleAr": "قياسي", "price": 10,
              "currency": "SAR", "checks": [] }
            """);

        Assert.Equal(ErrorCodes.PackageHasNoChecks, empty.Error!.Code);

        var duplicated = await PublishPackageBodyAsync(harness, created.Value.Id, """
            { "code": "PACK_STD", "title": "Standard", "titleAr": "قياسي", "price": 10,
              "currency": "SAR", "checks": [ { "checkCode": "SALARY" }, { "checkCode": "salary" } ] }
            """);

        Assert.Equal(ErrorCodes.DuplicateCheckInPackage, duplicated.Error!.Code);

        var unpriced = await PublishPackageBodyAsync(harness, created.Value.Id, """
            { "code": "PACK_STD", "title": "Standard", "titleAr": "قياسي", "price": 10,
              "currency": "SAR", "checks": [ { "checkCode": "SALARY", "isOptional": true } ] }
            """);

        Assert.Equal(ErrorCodes.OptionalCheckNeedsPrice, unpriced.Error!.Code);

        var unknown = await PublishPackageBodyAsync(harness, created.Value.Id, """
            { "code": "PACK_STD", "title": "Standard", "titleAr": "قياسي", "price": 10,
              "currency": "SAR", "checks": [ { "checkCode": "NOT_A_CHECK" } ] }
            """);

        Assert.Equal(ErrorCodes.PackageInvalid, unknown.Error!.Code);
    }

    [Fact]
    public async Task Adopting_a_package_adopts_its_checks_and_quotes_the_selected_optionals()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ReadyClientAsync(harness);

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: true));

        Assert.NotNull(configuration.Value.Package);
        Assert.Equal("PACK_STD", configuration.Value.Package!.PackageCode);
        Assert.Equal(500m, configuration.Value.Package.Price);
        Assert.Equal(2, configuration.Value.Checks.Count);
        Assert.Contains(configuration.Value.History, entry => entry.ConfigurationType == "package");

        var without = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .QuoteAsync(client.Id, new QuotePackageRequest()));

        Assert.Equal(500m, without.Value.Total);

        var with = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .QuoteAsync(client.Id, new QuotePackageRequest(["degree"])));

        Assert.Equal(650m, with.Value.Total);
        Assert.Equal("SAR", with.Value.Currency);
        Assert.Contains(with.Value.Lines, line => line.CheckCode == "DEGREE" && line.Selected);
        Assert.Contains(with.Value.Lines, line => line.CheckCode == "SALARY" && !line.IsOptional);
    }

    [Fact]
    public async Task A_keyword_needs_an_adopted_check_and_is_unique_inside_its_client()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ReadyClientAsync(harness);

        var unknown = await harness.WriteAsync(services => services
            .GetRequiredService<CheckKeywordAdmin>()
            .AddAsync(client.Id, new AddCheckKeywordRequest("NOPE", "doctorate")));

        Assert.Equal(ErrorCodes.CheckNotConfigured, unknown.Error!.Code);

        var added = await harness.WriteAsync(services => services
            .GetRequiredService<CheckKeywordAdmin>()
            .AddAsync(client.Id, new AddCheckKeywordRequest("DEGREE", "Doctorate")));

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal("en", added.Value.Language);

        var duplicate = await harness.WriteAsync(services => services
            .GetRequiredService<CheckKeywordAdmin>()
            .AddAsync(client.Id, new AddCheckKeywordRequest("SALARY", "  doctorate ")));

        Assert.Equal(ErrorCodes.CheckKeywordExists, duplicate.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(duplicate.Error.Code));
    }

    [Fact]
    public async Task Resolve_answers_the_package_members_with_their_schemas_and_price()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await ReadyClientAsync(harness);

        var resolved = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("ACME", SelectedOptionalChecks: ["DEGREE"])));

        Assert.True(resolved.IsSuccess, resolved.Error?.Message);

        var value = resolved.Value;

        Assert.Equal("PACK_STD", value.PackageCode);
        Assert.Equal(1, value.PackageVersion);
        Assert.Equal(2, value.Checks.Count);
        Assert.Equal(650m, value.QuoteTotal);

        var degree = value.Checks.Single(check => check.CheckCode == "DEGREE");
        Assert.True(degree.IsOptional);
        Assert.True(degree.InPackage);
        Assert.Equal(150m, degree.UnitCost);
        Assert.Equal("Education", degree.Family);
        Assert.Contains("\"code\":\"DEGREE\"", degree.DefinitionJson);
        Assert.False(string.IsNullOrWhiteSpace(degree.Fingerprint));

        // Without selecting the optional member only the required check is dispatched.
        var requiredOnly = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("ACME")));

        Assert.Single(requiredOnly.Value.Checks);
        Assert.Equal("SALARY", requiredOnly.Value.Checks[0].CheckCode);
        Assert.Equal(500m, requiredOnly.Value.QuoteTotal);
    }

    [Fact]
    public async Task Resolve_refuses_an_unknown_duplicate_wrong_package_or_unready_client()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await ReadyClientAsync(harness);

        var unknownCheck = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("ACME", RequestedChecks: ["NOPE"])));

        Assert.Equal(ErrorCodes.IntakeCheckUnresolved, unknownCheck.Error!.Code);

        var duplicated = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("ACME", RequestedChecks: ["SALARY", "salary"])));

        Assert.Equal(ErrorCodes.IntakeDuplicateCheck, duplicated.Error!.Code);

        var wrongPackage = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("ACME", PackageCode: "PACK_OTHER")));

        Assert.Equal(ErrorCodes.PackageNotConfigured, wrongPackage.Error!.Code);

        var noClient = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("GHOST")));

        Assert.Equal(ErrorCodes.ClientNotFound, noClient.Error!.Code);
        Assert.Equal(404, ErrorCodes.ToStatusCode(noClient.Error.Code));

        // A client with a workflow but no checks is refused before any pricing happens.
        var bare = await harness.CreateClientAsync("BARE");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(bare.Id, new AdoptCaseflowRequest(LifecycleId)));

        var notReady = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest("BARE")));

        Assert.Equal(ErrorCodes.ClientNotReady, notReady.Error!.Code);
    }

    [Fact]
    public async Task Free_text_adds_the_check_the_client_learned_and_is_reported_back()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ReadyClientAsync(harness);

        await harness.WriteAsync(services => services
            .GetRequiredService<CheckKeywordAdmin>()
            .AddAsync(client.Id, new AddCheckKeywordRequest("DEGREE", "Doctorate")));

        var resolved = await harness.ReadAsync(services => services
            .GetRequiredService<IntakeResolver>()
            .ResolveAsync(new IntakeResolveRequest(
                "ACME", FreeText: "I also need my doctorate attested")));

        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.Contains(resolved.Value.Checks, check => check.CheckCode == "DEGREE");
        Assert.Contains(resolved.Value.MatchedKeywords, match => match.CheckCode == "DEGREE");
    }
}
