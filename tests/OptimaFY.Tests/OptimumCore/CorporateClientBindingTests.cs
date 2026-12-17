using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Roadmap item 18: a corporate registers against a client, not on its own. The client's switches gate the
/// registration (and can auto-approve it), the IMS can filter by client and rebind, the portal cannot rebind,
/// and the profile prints the client binding and the reviewer's name.
/// </summary>
public sealed class CorporateClientBindingTests
{
    [Fact]
    public async Task The_public_picker_lists_only_published_clients_that_accept_business_partners()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness);
        await CorporateFixture.PrepareClientAsync(harness, "CLOSED", enableBusinessPartners: false);
        await CorporateFixture.PrepareClientAsync(
            harness, "AUTO", enableBusinessPartners: true, autoApproveBusinessPartners: true);

        var options = await harness.ReadAsync(services => services.GetRequiredService<CorporateDirectory>()
            .ListClientsAsync());

        Assert.Equal(
            ["AUTO", "SCE"],
            options.Select(option => option.ClientCode).OrderBy(code => code, StringComparer.Ordinal).ToArray());
        Assert.True(options.Single(option => option.ClientCode == "AUTO").AutoApprove);
        Assert.False(options.Single(option => option.ClientCode == "SCE").AutoApprove);
        Assert.DoesNotContain(options, option => option.ClientCode == "CLOSED");
    }

    [Fact]
    public async Task Registration_refuses_an_unknown_client()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness);

        var result = await CorporateFixture.RegisterAsync(
            harness, CorporateFixture.RegisterRequest(clientCode: "NOPE"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);
    }

    [Fact]
    public async Task Registration_refuses_a_client_that_does_not_accept_business_partners()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness, enableBusinessPartners: false);

        var result = await CorporateFixture.RegisterAsync(harness);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.CorporateRegistrationClosed, result.Error!.Code);
        Assert.Equal(0, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.CountAsync()));
    }

    [Fact]
    public async Task Registration_binds_the_client_and_the_profile_carries_it()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await CorporateFixture.PrepareClientAsync(harness);

        var corporate = await CorporateFixture.RegisteredAsync(
            harness,
            CorporateFixture.RegisterRequest() with
            {
                TradeName = "Al Noor",
                BusinessActivity = "Trading",
                Website = "https://alnoor.example",
                CountryOfRegistration = "SA",
                CountryOfOperation = "SA",
                City = "Riyadh",
            });

        Assert.Equal(client.Id, corporate.ClientId);
        Assert.Equal("Al Noor", corporate.TradeName);
        Assert.Equal("Trading", corporate.BusinessActivity);
        Assert.Equal("https://alnoor.example", corporate.Website);
        Assert.Equal("Riyadh", corporate.City);

        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);
        var profile = await harness.ReadAsync(services => services.GetRequiredService<CorporateDirectory>()
            .GetProfileAsync(ownerId));

        Assert.True(profile.IsSuccess, profile.Error?.Message);
        Assert.Equal(client.Id, profile.Value.ClientId);
        Assert.Equal(CorporateFixture.ClientCode, profile.Value.ClientCode);
        Assert.Equal("Client SCE", profile.Value.ClientName);
        Assert.Equal("Al Noor", profile.Value.TradeName);
    }

    [Fact]
    public async Task The_portal_edits_the_new_profile_fields_but_cannot_rebind_the_client()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness);
        var corporate = await CorporateFixture.RegisteredAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        var rebind = await harness.WriteAsync(services => services.GetRequiredService<CorporateDirectory>()
            .UpdateProfileAsync(ownerId, new CorporateProfileUpdateRequest(ClientId: Guid.NewGuid())));

        Assert.True(rebind.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, rebind.Error!.Code);

        var updated = await harness.WriteAsync(services => services.GetRequiredService<CorporateDirectory>()
            .UpdateProfileAsync(ownerId, new CorporateProfileUpdateRequest(
                TradeName: "Noor Trading",
                Website: "https://noor.example",
                City: "Jeddah")));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal("Noor Trading", updated.Value.TradeName);
        Assert.Equal("https://noor.example", updated.Value.Website);
        Assert.Equal("Jeddah", updated.Value.City);
        Assert.Equal(CorporateFixture.CorporateName, updated.Value.CorporateName);
        Assert.Equal(corporate.ClientId, updated.Value.ClientId);
    }

    [Fact]
    public async Task An_auto_approving_client_registers_the_corporate_active_without_a_payment_method()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness);
        await CorporateFixture.PrepareClientAsync(
            harness, "AUTO", enableBusinessPartners: true, autoApproveBusinessPartners: true);

        var corporate = await CorporateFixture.RegisteredAsync(
            harness, CorporateFixture.RegisterRequest(clientCode: "AUTO"));

        Assert.Equal(CorporateReviewStatus.Active, corporate.ReviewStatus);
        Assert.True(corporate.IsActive);
        Assert.Null(corporate.PaymentMethod);
        Assert.Null(corporate.ReviewedBy);
        Assert.NotNull(corporate.ReviewedAt);
        Assert.Contains("Auto-approved", corporate.Remarks, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_ims_list_filters_by_client_and_the_profile_names_the_reviewer()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness);
        await CorporateFixture.PrepareClientAsync(
            harness, "AUTO", enableBusinessPartners: true, autoApproveBusinessPartners: true);
        await CorporateFixture.ApprovedAsync(harness);
        var beta = await CorporateFixture.RegisteredAsync(
            harness,
            CorporateFixture.RegisterRequest(corporateName: "Beta Works", email: "beta@example.com", clientCode: "AUTO"));

        var filtered = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListAsync(new CorporateQuery(ClientCode: "auto"), new PageRequest(1, 25)));

        Assert.True(filtered.IsSuccess, filtered.Error?.Message);
        Assert.Equal(1, filtered.Value.TotalCount);
        Assert.Equal(beta.Id, filtered.Value.Items.Single().Profile.Id);
        Assert.Equal("AUTO", filtered.Value.Items.Single().Profile.ClientCode);

        var kam = await harness.SeedAgentAsync("KAM-18", [Roles.KeyAccountManager]);

        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var corporate = await db.Corporates.SingleAsync(row => row.Id == beta.Id);

            corporate.Review(
                CorporateReviewStatus.Active,
                CorporatePaymentMethod.MonthlyInvoice,
                "KYC checked.",
                kam.Id,
                OptimumCoreHarness.Now);

            await db.SaveChangesAsync();
        });

        var profile = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .GetAsync(beta.Id));

        Assert.True(profile.IsSuccess, profile.Error?.Message);
        Assert.Equal(kam.Id, profile.Value.ReviewedBy);
        Assert.Equal("User KAM-18", profile.Value.ReviewedByName);
    }

    [Fact]
    public async Task The_ims_can_rebind_a_corporate_to_another_client()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.PrepareClientAsync(harness);
        var other = await CorporateFixture.PrepareClientAsync(harness, "AUTO");
        var corporate = await CorporateFixture.RegisteredAsync(harness);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .UpdateAsync(corporate.Id, new CorporateProfileUpdateRequest(ClientId: Guid.NewGuid())));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, unknown.Error!.Code);

        var rebound = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .UpdateAsync(corporate.Id, new CorporateProfileUpdateRequest(ClientId: other.Id)));

        Assert.True(rebound.IsSuccess, rebound.Error?.Message);
        Assert.Equal(other.Id, rebound.Value.ClientId);
        Assert.Equal("AUTO", rebound.Value.ClientCode);
    }
}
