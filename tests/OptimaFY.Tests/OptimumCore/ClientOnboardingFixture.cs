using Microsoft.Extensions.DependencyInjection;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// A client that can actually be published: a country, a bound workflow, an adopted check, an offered
/// package priced in two currencies and one personal-data field. Built through the real services, so the
/// fixture proves the publishable path rather than describing it.
/// </summary>
internal static class ClientOnboardingFixture
{
    public const string DefinitionId = "optimafy-case-lifecycle";

    public const string CheckJson = """
        { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
          { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true, "maxLength": 50 } ] }
        """;

    public static async Task<Client> PrepareAsync(OptimumCoreHarness harness, string clientCode = "ACME")
    {
        await harness.SeedLookupsAsync();

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest(DefinitionId, "Case lifecycle", "Lifecycle.")));

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync(DefinitionId,
                new PublishWorkflowVersionRequest(WorkflowDefinitionCatalogTests.SequenceOnly)));

        var check = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .CreateAsync(new CreateCheckDefinitionRequest(
                "SALARY", "Salary certificate", "Payroll check.", Family: "Employment")));

        Assert.True(check.IsSuccess, check.Error?.Message);

        var publishedCheck = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .PublishAsync(check.Value.Id, new PublishCheckVersionRequest(CheckJson)));

        Assert.True(publishedCheck.IsSuccess, publishedCheck.Error?.Message);

        var client = await harness.CreateClientAsync(clientCode);

        await harness.SetClientCountryAsync(client.Id, "SA");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        var adoptedCheck = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(check.Value.Id)));

        Assert.True(adoptedCheck.IsSuccess, adoptedCheck.Error?.Message);

        var package = await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .AuthorAsync(client.Id, new AuthorClientPackageRequest(
                "PACK_STANDARD",
                "Standard package",
                ["SALARY"],
                [new ClientPackagePriceRequest("SAR", 500m), new ClientPackagePriceRequest("KWD", 40m)])));

        Assert.True(package.IsSuccess, package.Error?.Message);

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientPersonalDataAdmin>()
            .AddAsync(client.Id, new AddPersonalDataFieldRequest("APPLICANT_NAME", "Applicant name", "Text")));

        return client;
    }
}
