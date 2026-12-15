using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>The append-only applicant activity log and its ALCOA+ hash chain.</summary>
public sealed class ApplicantActivityLogTests
{
    [Fact]
    public async Task The_activity_log_records_the_whole_flow_and_its_hash_chain_verifies()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;

        await ApplicantCasePortalFixture.CompleteDraftAsync(harness, applicant.Id);

        var page = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantActivities>().ListAsync(applicant.Id));

        Assert.True(page.ChainValid, $"Chain broken at {page.ChainBrokenAtSequence}");
        Assert.True(page.TotalCount >= 5);

        var actions = page.Items.Select(item => item.Action).ToArray();

        Assert.Contains(ApplicantActivityActions.DraftSaved, actions);
        Assert.Contains(ApplicantActivityActions.DocumentUploaded, actions);
        Assert.Contains(ApplicantActivityActions.DraftValidated, actions);
        Assert.Contains(ApplicantActivityActions.LoaSigned, actions);
        Assert.Equal(
            Enumerable.Range(1, page.Items.Count).Select(number => (long)number),
            page.Items.Select(item => item.Sequence));
        Assert.All(page.Items, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Actor));
            Assert.Equal(64, item.Hash.Length);
        });

        var stored = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>()
            .ApplicantActivities.CountAsync());

        Assert.Equal(page.TotalCount, stored);
    }
}
