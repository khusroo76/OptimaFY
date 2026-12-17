using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Corporates;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The IMS List Corporate screen catch-up (roadmap item 19, slice 8): the rows carry the corporate's
/// applications count, the corporate-name and client filters narrow the list, and the KPI strip counts the
/// pending, active and suspended corporates beside the users, wallet and demo requests.
/// </summary>
public sealed class CorporateAdminScreenTests
{
    [Fact]
    public async Task The_list_carries_the_applications_count_and_the_filters_narrow_it()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await CorporateFixture.PrepareClientAsync(harness, ApplicantCasePortalFixture.ClientCode);

        var approved = await CorporateFixture.ApprovedAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: ApplicantCasePortalFixture.ClientCode));
        var pending = await CorporateFixture.RegisteredAsync(
            harness,
            CorporateFixture.RegisterRequest(
                corporateName: "Beta Trading Co.",
                email: "beta@alnoor.example",
                clientCode: ApplicantCasePortalFixture.ClientCode));

        harness.CorporateCases
            .Seed(approved.Id, "REF-1", "Submitted", "InProgress")
            .Seed(approved.Id, "REF-2", "Finalised", "Completed");

        var all = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListAsync(new CorporateQuery(), new PageRequest(1, 25)));

        Assert.True(all.IsSuccess, all.Error?.Message);
        Assert.Equal(2, all.Value.TotalCount);
        Assert.Equal(2, all.Value.Items.Single(row => row.Profile.Id == approved.Id).ApplicationsCount);
        Assert.Equal(0, all.Value.Items.Single(row => row.Profile.Id == pending.Id).ApplicationsCount);

        var byName = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListAsync(new CorporateQuery(CorporateName: "Beta"), new PageRequest(1, 25)));

        Assert.True(byName.IsSuccess, byName.Error?.Message);
        Assert.Equal(pending.Id, byName.Value.Items.Single().Profile.Id);

        var byClient = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListAsync(new CorporateQuery(ClientCode: ApplicantCasePortalFixture.ClientCode), new PageRequest(1, 25)));

        Assert.True(byClient.IsSuccess, byClient.Error?.Message);
        Assert.Equal(2, byClient.Value.TotalCount);
        Assert.All(byClient.Value.Items, row =>
            Assert.Equal(ApplicantCasePortalFixture.ClientCode, row.Profile.ClientCode));

        var summary = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .SummaryAsync());

        Assert.Equal(2, summary.TotalCorporates);
        Assert.Equal(1, summary.PendingCorporates);
        Assert.Equal(1, summary.ActiveCorporates);
        Assert.Equal(0, summary.SuspendedCorporates);

        var suspended = await CorporateFixture.ReviewAsync(
            harness, approved.Id, "suspended", paymentMethod: null);

        Assert.True(suspended.IsSuccess, suspended.Error?.Message);

        var afterSuspend = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .SummaryAsync());

        Assert.Equal(0, afterSuspend.ActiveCorporates);
        Assert.Equal(1, afterSuspend.SuspendedCorporates);
    }
}
