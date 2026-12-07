using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The three lifecycle rules the in-flight guards exist for:
/// <list type="number">
///   <item>a client cannot be left without its key account manager while it has cases in flight;</item>
///   <item>deactivating a client deactivates its in-flight cases;</item>
///   <item>a global definition cannot be retired while a case is in flight on it.</item>
/// </list>
/// Every one of them fails closed when the case engine cannot answer.
/// </summary>
public sealed class ClientInFlightRulesTests
{
    private const string DefinitionId = "optimafy-case-lifecycle";

    private const string EducationCheck = """
        { "code": "EDUCATION", "title": "Education certificate", "titleAr": "شهادة التعليم", "fields": [
          { "code": "institution", "label": "Institution", "labelAr": "المؤسسة", "dataType": "text", "required": true, "maxLength": 80 } ] }
        """;

    private static async Task<Guid> PublishLifecycleAsync(OptimumCoreHarness harness)
    {
        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest(DefinitionId, "Case lifecycle", "Lifecycle.")));

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync(DefinitionId, new PublishWorkflowVersionRequest(
                WorkflowDefinitionCatalogTests.SequenceOnly)));

        var check = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .CreateAsync(new CreateCheckDefinitionRequest("EDUCATION", "Education certificate", "Education.", Family: "Education")));

        await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .PublishAsync(check.Value.Id, new PublishCheckVersionRequest(EducationCheck)));

        return check.Value.Id;
    }

    [Fact]
    public async Task A_client_keeps_its_kam_while_a_case_is_in_flight()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var kam = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        var client = await harness.CreateClientAsync("ACME", kam.Id);

        harness.InFlight.Open("ACME");

        var cleared = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .AssignKamAsync(client.Id, null));

        Assert.True(cleared.IsFailure);
        Assert.Equal(ErrorCodes.ClientHasOpenCases, cleared.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(cleared.Error.Code));

        var stored = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(entity => entity.Id == client.Id));

        Assert.Equal(kam.Id, stored.KamAgentId);
    }

    [Fact]
    public async Task A_client_can_be_orphaned_once_its_cases_have_finished()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var kam = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        var client = await harness.CreateClientAsync("ACME", kam.Id);

        harness.InFlight.Open("ACME").Close("ACME");

        var cleared = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .AssignKamAsync(client.Id, null));

        Assert.True(cleared.IsSuccess, cleared.Error?.Message);
        Assert.Null(cleared.Value.KamAgentId);
    }

    [Fact]
    public async Task Moving_a_client_to_another_kam_is_recorded_on_its_timeline()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var first = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        var second = await harness.SeedAgentAsync("KAM-2", [Roles.KeyAccountManager]);
        var client = await harness.CreateClientAsync("ACME", first.Id);

        // Moving to another owner is a migration, not an orphan, so in-flight cases do not block it.
        harness.InFlight.Open("ACME");

        var moved = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .AssignKamAsync(client.Id, second.Id));

        Assert.True(moved.IsSuccess, moved.Error?.Message);

        var timeline = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .HistoryAsync(client.Id));

        var entry = Assert.Single(timeline);

        Assert.Equal(ConfigurationTypes.Client, entry.ConfigurationType);
        Assert.Equal("ClientUpdated", entry.ChangeType);
        Assert.Equal("ACME", entry.ReferenceCode);
    }

    [Fact]
    public async Task Deactivating_a_client_deactivates_its_in_flight_cases()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await harness.CreateClientAsync("ACME");

        harness.InFlight.Open("ACME").Open("ACME");

        var deactivated = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetActiveAsync(client.Id, active: false));

        Assert.True(deactivated.IsSuccess, deactivated.Error?.Message);
        Assert.Equal("Inactive", deactivated.Value.Status);
        Assert.Equal(["ACME"], harness.InFlight.Deactivated);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<UserAuditLog>()
            .ListAsync(AuditEntityTypes.Client, client.Id, UserAuditActions.ClientDeactivated,
                new PageRequest(1, 10)));

        Assert.Contains(audit.Items, entry => entry.Summary.Contains("2 in-flight case(s) cancelled"));
    }

    [Fact]
    public async Task A_client_is_left_active_when_case_engine_cannot_deactivate_its_cases()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await harness.CreateClientAsync("ACME");

        harness.InFlight.Unavailable = true;

        var deactivated = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetActiveAsync(client.Id, active: false));

        Assert.True(deactivated.IsFailure);
        Assert.Equal(ErrorCodes.DependencyUnavailable, deactivated.Error!.Code);

        var stored = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(entity => entity.Id == client.Id));

        Assert.True(stored.IsActive);
    }

    [Fact]
    public async Task An_unreachable_case_engine_refuses_the_orphan()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var kam = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        var client = await harness.CreateClientAsync("ACME", kam.Id);

        harness.InFlight.Unavailable = true;

        var cleared = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .AssignKamAsync(client.Id, null));

        Assert.True(cleared.IsFailure);
        Assert.Equal(ErrorCodes.DependencyUnavailable, cleared.Error!.Code);
    }

    [Fact]
    public async Task A_workflow_definition_cannot_be_retired_while_a_case_is_in_flight()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await PublishLifecycleAsync(harness);

        harness.InFlight.Open("ACME", definitionId: DefinitionId);

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .RetireAsync(DefinitionId));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.DefinitionInUse, refused.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(refused.Error.Code));
    }

    [Fact]
    public async Task Retiring_a_workflow_definition_withdraws_it_from_adoption()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await PublishLifecycleAsync(harness);

        var client = await harness.CreateClientAsync("ACME");

        harness.InFlight.Open("ACME", definitionId: DefinitionId).Close("ACME");

        var retired = await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .RetireAsync(DefinitionId));

        Assert.True(retired.IsSuccess, retired.Error?.Message);
        Assert.Equal("Retired", retired.Value.Status);

        var adopted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        Assert.True(adopted.IsFailure);
        Assert.Equal(ErrorCodes.WorkflowNotAssignable, adopted.Error!.Code);
    }

    [Fact]
    public async Task A_check_definition_cannot_be_retired_while_a_case_runs_it()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PublishLifecycleAsync(harness);

        harness.InFlight.Open("ACME", definitionId: DefinitionId, "EDUCATION");

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .RetireAsync(checkId));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.DefinitionInUse, refused.Error!.Code);

        harness.InFlight.Close("ACME");

        var retired = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .RetireAsync(checkId));

        Assert.True(retired.IsSuccess, retired.Error?.Message);
        Assert.Equal("Retired", retired.Value.Status);
    }

    [Fact]
    public async Task Retiring_a_definition_is_refused_when_the_case_engine_cannot_answer()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PublishLifecycleAsync(harness);

        harness.InFlight.Unavailable = true;

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<CheckDefinitionCatalog>()
            .RetireAsync(checkId));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.DependencyUnavailable, refused.Error!.Code);
    }

    [Fact]
    public async Task The_client_list_reports_what_a_client_still_needs_before_it_can_run_cases()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PublishLifecycleAsync(harness);
        var client = await harness.CreateClientAsync("ACME");

        var before = await harness.ReadAsync(services => services
            .GetRequiredService<ClientDirectory>()
            .GetAsync(client.Id));

        Assert.False(before.Value.Ready);
        Assert.Equal([ClientReadiness.Caseflow, ClientReadiness.Checks], before.Value.Missing);

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        var after = await harness.ReadAsync(services => services
            .GetRequiredService<ClientDirectory>()
            .GetAsync(client.Id));

        Assert.True(after.Value.Ready);
        Assert.Empty(after.Value.Missing!);
    }

    [Fact]
    public async Task The_internal_configuration_read_serves_the_versions_a_case_must_pin()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var checkId = await PublishLifecycleAsync(harness);
        var client = await harness.CreateClientAsync("acme");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCaseflowAsync(client.Id, new AdoptCaseflowRequest(DefinitionId)));

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(checkId)));

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetConfigurationForClientCodeAsync("ACME"));

        Assert.True(configuration.IsSuccess, configuration.Error?.Message);

        var value = configuration.Value;

        Assert.Equal("ACME", value.ClientCode);
        Assert.True(value.IsReady);
        Assert.True(value.IsActive);
        Assert.Empty(value.Missing);
        Assert.Equal(DefinitionId, value.Caseflow!.DefinitionId);
        Assert.Equal(1, value.Caseflow.Version);
        Assert.Equal(64, value.Caseflow.Fingerprint.Length);

        var check = Assert.Single(value.Checks);

        Assert.Equal("EDUCATION", check.CheckCode);
        Assert.Equal(1, check.Version);
        Assert.Equal(64, check.Fingerprint.Length);
    }

    [Fact]
    public async Task An_unknown_client_code_answers_client_not_found()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var configuration = await harness.ReadAsync(services => services
            .GetRequiredService<ClientConfigurationReader>()
            .GetConfigurationForClientCodeAsync("NOPE"));

        Assert.True(configuration.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotFound, configuration.Error!.Code);
    }
}
