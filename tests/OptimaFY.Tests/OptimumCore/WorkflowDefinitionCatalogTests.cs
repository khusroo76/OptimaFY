using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Definitions;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The authoring half of the 5a split: OptimumCore stores, validates and versions workflow JSON and
/// never executes it. The allow-list is the contract that keeps an authored document inside the set of
/// graphs CaseEngine can materialise, so it is tested directly.
/// </summary>
public sealed class WorkflowDefinitionCatalogTests
{
    internal const string SequenceOnly =
        """{"activities":[{"id":"a1","type":"Sequence"},{"id":"a2","type":"CallOptimaFyEndpointActivity"}]}""";

    internal const string SequencedV2 =
        """{"activities":[{"id":"b1","type":"Sequence"},{"id":"b2","type":"If"},{"id":"b3","type":"SendAttemptNotificationActivity"}]}""";

    [Fact]
    public void A_body_using_an_unknown_activity_is_rejected()
    {
        var result = WorkflowDefinitionRules.Validate(
            """{"activities":[{"id":"a1","type":"RunScript"},{"id":"a2","type":"Sequence"}]}""");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.UnsupportedActivityType, result.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public void A_body_without_activities_is_rejected()
    {
        var missing = WorkflowDefinitionRules.Validate("""{"name":"empty"}""");
        var empty = WorkflowDefinitionRules.Validate("""{"activities":[]}""");

        Assert.Equal(ErrorCodes.ValidationFailed, missing.Error!.Code);
        Assert.Equal(ErrorCodes.ValidationFailed, empty.Error!.Code);
    }

    [Fact]
    public void A_duplicate_activity_id_is_rejected()
    {
        var result = WorkflowDefinitionRules.Validate(
            """{"activities":[{"id":"a1","type":"Sequence"},{"id":"a1","type":"If"}]}""");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);
    }

    [Fact]
    public void The_export_form_of_a_type_name_is_accepted()
    {
        var result = WorkflowDefinitionRules.Validate(
            """{"activities":[{"id":"a1","type":"Elsa.Activities.Sequence, Elsa.Core"}]}""");

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(1, result.Value.ActivityCount);
        Assert.Equal("Sequence", result.Value.ActivityTypes[0]);
    }

    [Fact]
    public void The_fingerprint_is_stable_for_the_same_text_and_changes_with_it()
    {
        var first = WorkflowDefinitionRules.Validate(SequenceOnly);
        var again = WorkflowDefinitionRules.Validate(SequenceOnly);
        var other = WorkflowDefinitionRules.Validate(SequencedV2);

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value.Fingerprint, again.Value.Fingerprint);
        Assert.NotEqual(first.Value.Fingerprint, other.Value.Fingerprint);
        Assert.Equal(64, first.Value.Fingerprint.Length);
    }

    [Fact]
    public async Task Publishing_increments_the_version_and_the_manifest_reports_the_newest()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest(
                "optimafy-case-lifecycle", "Case lifecycle", "The code-first lifecycle.")));

        var v1 = await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync("optimafy-case-lifecycle", new PublishWorkflowVersionRequest(SequenceOnly)));

        var v2 = await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync("optimafy-case-lifecycle", new PublishWorkflowVersionRequest(SequencedV2)));

        Assert.True(v1.IsSuccess, v1.Error?.Message);
        Assert.Equal(1, v1.Value.Version);
        Assert.Equal(2, v2.Value.Version);

        var manifest = await harness.ReadAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .ManifestAsync());

        var entry = Assert.Single(manifest);
        Assert.Equal(2, entry.Version);
        Assert.Equal(v2.Value.Fingerprint, entry.Fingerprint);
    }

    [Fact]
    public async Task A_published_version_can_be_read_back_byte_for_byte()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest("wf", "Workflow", "")));

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .PublishAsync("wf", new PublishWorkflowVersionRequest(SequenceOnly)));

        var version = await harness.ReadAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .GetVersionAsync("wf", 1));

        Assert.True(version.IsSuccess, version.Error?.Message);
        Assert.Equal(SequenceOnly, version.Value.WorkflowJson);
        Assert.Equal(WorkflowDefinitionRules.Fingerprint(SequenceOnly), version.Value.Fingerprint);
    }

    [Fact]
    public async Task A_duplicate_definition_id_is_a_conflict()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest("wf", "Workflow", "")));

        var duplicate = await harness.WriteAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .CreateAsync(new CreateWorkflowDefinitionRequest("wf", "Workflow again", "")));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.WorkflowDefinitionExists, duplicate.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(duplicate.Error.Code));
    }

    [Fact]
    public async Task An_unknown_version_answers_a_bad_request_through_the_service()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var missing = await harness.ReadAsync(services => services
            .GetRequiredService<WorkflowDefinitionCatalog>()
            .GetVersionAsync("never-published", 3));

        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorCodes.WorkflowVersionUnknown, missing.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(missing.Error.Code));
    }
}
