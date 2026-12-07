using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Copy-on-adopt and migrate: the lifecycle that makes a client's configuration independent of the
/// global catalogue, plus the derived <c>updateAvailable</c> flag the dashboard reads.
/// </summary>
public sealed class ClientConfigurationTests
{
    private const string DefinitionId = "optimafy-case-lifecycle";

    private static async Task PublishAsync(OptimumCoreHarness harness, string json)
    {
        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync(DefinitionId, new PublishWorkflowVersionRequest(json)));
    }

    private static async Task BootstrapAsync(OptimumCoreHarness harness)
    {
        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest(DefinitionId, "Case lifecycle", "Lifecycle.")));
    }

    [Fact]
    public async Task Adopting_freezes_the_version_and_reports_no_update()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var client = await harness.CreateClientAsync("ACME");

        var adopted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.True(adopted.IsSuccess, adopted.Error?.Message);
        Assert.Equal(1, adopted.Value.Version);
        Assert.Equal(1, adopted.Value.LatestVersion);
        Assert.False(adopted.Value.UpdateAvailable);
        Assert.Equal("Active", adopted.Value.Status);
        Assert.Equal(WorkflowDefinitionCatalogTests.SequenceOnly, adopted.Value.WorkflowJson);
    }

    [Fact]
    public async Task A_new_publish_flips_update_available_without_touching_the_copy()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequencedV2);

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: false));

        Assert.True(configuration.IsSuccess, configuration.Error?.Message);
        Assert.NotNull(configuration.Value.Caseflow);
        Assert.True(configuration.Value.Caseflow!.UpdateAvailable);
        Assert.Equal(2, configuration.Value.Caseflow.LatestVersion);

        // The frozen copy is untouched: still v1 bytes, still v1.
        Assert.Equal(1, configuration.Value.Caseflow.Version);
        Assert.Equal(WorkflowDefinitionCatalogTests.SequenceOnly, configuration.Value.Caseflow.WorkflowJson);
    }

    [Fact]
    public async Task Migrating_retires_the_old_copy_and_writes_two_history_entries()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequencedV2);

        var migrated = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.True(migrated.IsSuccess, migrated.Error?.Message);
        Assert.Equal(2, migrated.Value.Version);
        Assert.False(migrated.Value.UpdateAvailable);
        Assert.Equal(WorkflowDefinitionCatalogTests.SequencedV2, migrated.Value.WorkflowJson);

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: true));

        Assert.Equal(2, configuration.Value.History.Count);
        Assert.Contains(configuration.Value.History, entry => entry.ChangeType == "Adopted" && entry.ToVersion == 1);
        Assert.Contains(configuration.Value.History,
            entry => entry.ChangeType == "Migrated" && entry.FromVersion == 1 && entry.ToVersion == 2);
    }

    [Fact]
    public async Task Re_adopting_the_same_version_is_idempotent()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var client = await harness.CreateClientAsync("ACME");

        var first = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        var second = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.Equal(first.Value.Id, second.Value.Id);

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetAsync(client.Id, includeHistory: true));

        Assert.Single(configuration.Value.History);
    }

    [Fact]
    public async Task Adopting_a_draft_definition_is_not_assignable()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);

        var client = await harness.CreateClientAsync("ACME");

        var result = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.WorkflowNotAssignable, result.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public async Task An_inactive_client_cannot_adopt_a_workflow()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetActiveAsync(client.Id, active: false));

        var result = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ClientInactive, result.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public async Task Two_clients_on_the_same_version_own_independent_copies()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var first = await harness.CreateClientAsync("ACME");
        var second = await harness.CreateClientAsync("BETA");

        var adoptedByFirst = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(first.Id, new AdoptCaseflowRequest(DefinitionId)));

        var adoptedBySecond = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(second.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.NotEqual(adoptedByFirst.Value.Id, adoptedBySecond.Value.Id);
        Assert.Equal(adoptedByFirst.Value.WorkflowJson, adoptedBySecond.Value.WorkflowJson);
    }

    [Fact]
    public async Task The_internal_read_serves_the_copy_with_its_fingerprint()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await BootstrapAsync(harness);
        await PublishAsync(harness, WorkflowDefinitionCatalogTests.SequenceOnly);

        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        var byCode = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetCaseflowForClientCodeAsync("acme"));

        Assert.True(byCode.IsSuccess, byCode.Error?.Message);
        Assert.Equal("ACME", byCode.Value.ClientCode);
        Assert.Equal(1, byCode.Value.Version);
        Assert.Equal(
            WorkflowDefinitionRules.Fingerprint(WorkflowDefinitionCatalogTests.SequenceOnly),
            byCode.Value.Fingerprint);
    }

    [Fact]
    public async Task A_client_without_a_workflow_answers_caseflow_not_found()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await harness.CreateClientAsync("ACME");

        var result = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetCaseflowForClientAsync(client.Id));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.CaseflowNotFound, result.Error!.Code);
        Assert.Equal(404, ErrorCodes.ToStatusCode(result.Error.Code));
    }
}
