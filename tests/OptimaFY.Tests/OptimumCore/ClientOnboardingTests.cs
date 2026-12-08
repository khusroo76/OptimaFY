using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The onboarding ladder: draft -> submitted -> approved | rejected -> published. What is under test is
/// that each step names the configuration version it was taken on, that publication is validated against
/// the live tables, and that an edit after a release drops the record back to draft.
/// </summary>
public sealed class ClientOnboardingTests
{
    [Fact]
    public async Task A_configured_client_walks_the_ladder_to_published()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        var submitted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .SubmitAsync(client.Id));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        Assert.Equal("Submitted", submitted.Value.OnboardingStatus);
        Assert.NotNull(submitted.Value.SubmittedAt);

        var approved = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .ApproveAsync(client.Id));

        Assert.True(approved.IsSuccess, approved.Error?.Message);
        Assert.Equal("Approved", approved.Value.OnboardingStatus);

        var published = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .PublishAsync(client.Id));

        Assert.True(published.IsSuccess, published.Error?.Message);
        Assert.Equal(1, published.Value.PublicationNumber);
        Assert.Equal(64, published.Value.Fingerprint.Length);
        Assert.Contains("PACK_STANDARD", published.Value.SnapshotJson);
        Assert.Contains("KWD", published.Value.SnapshotJson);

        var history = await harness.ReadAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .HistoryAsync(client.Id));

        Assert.Equal(
            ["Published", "Approved", "Submitted"],
            history.Value.Select(entry => entry.Action).ToArray());

        var record = await harness.ReadAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .GetAsync(client.Id));

        Assert.Equal("Published", record.Value.OnboardingStatus);
        Assert.False(record.Value.HasUnpublishedChanges);
        Assert.Equal(record.Value.ConfigurationVersion, record.Value.PublishedVersion);
    }

    [Fact]
    public async Task Publishing_an_empty_client_names_every_blocker()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await harness.CreateClientAsync("EMPTY");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .SubmitAsync(client.Id));

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .ApproveAsync(client.Id));

        var published = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .PublishAsync(client.Id));

        Assert.True(published.IsFailure);
        Assert.Equal(ErrorCodes.ClientPublishBlocked, published.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(published.Error.Code));

        var review = await harness.ReadAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .ReviewDetailsAsync(client.Id));

        Assert.True(review.IsSuccess, review.Error?.Message);
        Assert.Equal(
            [
                ClientPublishBlockers.Country,
                ClientPublishBlockers.Caseflow,
                ClientPublishBlockers.Checks,
                ClientPublishBlockers.Packages,
                ClientPublishBlockers.PersonalData,
            ],
            review.Value.BlockingIssues.ToArray());
    }

    [Fact]
    public async Task A_rejection_needs_a_reason_and_resubmission_keeps_the_version()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .SubmitAsync(client.Id));

        var reasonless = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .RejectAsync(client.Id, new RejectClientRequest("  ")));

        Assert.True(reasonless.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, reasonless.Error!.Code);

        var rejected = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .RejectAsync(client.Id, new RejectClientRequest("Package price is missing in KWD.")));

        Assert.True(rejected.IsSuccess, rejected.Error?.Message);
        Assert.Equal("Rejected", rejected.Value.OnboardingStatus);
        Assert.Equal("Package price is missing in KWD.", rejected.Value.RejectionReason);

        var resubmitted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .SubmitAsync(client.Id));

        Assert.True(resubmitted.IsSuccess, resubmitted.Error?.Message);
        Assert.Equal("Submitted", resubmitted.Value.OnboardingStatus);
        Assert.Null(resubmitted.Value.RejectionReason);

        var history = await harness.ReadAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .HistoryAsync(client.Id));

        Assert.Contains(history.Value, entry => entry.Action == "Resubmitted");
        Assert.Contains(history.Value, entry => entry.Action == "Rejected" && entry.Reason is not null);
    }

    [Fact]
    public async Task Approving_before_submitting_is_a_state_error()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        var approved = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .ApproveAsync(client.Id));

        Assert.True(approved.IsFailure);
        Assert.Equal(ErrorCodes.ClientOnboardingStateInvalid, approved.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(approved.Error.Code));
    }

    [Fact]
    public async Task Editing_a_released_record_drops_it_back_to_draft()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await ClientOnboardingFixture.PrepareAsync(harness);

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .SubmitAsync(client.Id));

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .ApproveAsync(client.Id));

        var published = await harness.WriteAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .PublishAsync(client.Id));

        Assert.True(published.IsSuccess, published.Error?.Message);

        var package = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ClientCheckPackages.SingleAsync(row => row.ClientId == client.Id));

        var repriced = await harness.WriteAsync(services => services
            .GetRequiredService<ClientPackageAdmin>()
            .SetPriceAsync(client.Id, package.Id, "SAR", new SetClientPackagePriceRequest(625m)));

        Assert.True(repriced.IsSuccess, repriced.Error?.Message);

        var record = await harness.ReadAsync(services => services
            .GetRequiredService<ClientOnboardingAdmin>()
            .GetAsync(client.Id));

        Assert.Equal("Draft", record.Value.OnboardingStatus);
        Assert.True(record.Value.HasUnpublishedChanges);
        Assert.Equal(published.Value.ConfigurationVersion, record.Value.PublishedVersion);
    }
}
