using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Roadmap item 18: a client's two business-partner switches. Both default off, an omitted switch keeps its
/// value, and turning registration off turns auto-approval off with it - auto-approving a registration that
/// cannot happen is not a state the model keeps.
/// </summary>
public sealed class ClientPortalFeatureTests
{
    [Fact]
    public async Task Portal_features_default_off_stay_on_omission_and_auto_approval_follows_registration()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("PFE");

        var defaulted = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(client.Id, enableBusinessPartners: null, autoApproveBusinessPartners: null));

        Assert.True(defaulted.IsSuccess, defaulted.Error?.Message);
        Assert.False(defaulted.Value.EnableBusinessPartners);
        Assert.False(defaulted.Value.AutoApproveBusinessPartners);

        var enabled = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(client.Id, enableBusinessPartners: true, autoApproveBusinessPartners: true));

        Assert.True(enabled.IsSuccess, enabled.Error?.Message);
        Assert.True(enabled.Value.EnableBusinessPartners);
        Assert.True(enabled.Value.AutoApproveBusinessPartners);

        var turnedOff = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(client.Id, enableBusinessPartners: false, autoApproveBusinessPartners: null));

        Assert.True(turnedOff.IsSuccess, turnedOff.Error?.Message);
        Assert.False(turnedOff.Value.EnableBusinessPartners);
        Assert.False(turnedOff.Value.AutoApproveBusinessPartners);

        var kept = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(client.Id, enableBusinessPartners: null, autoApproveBusinessPartners: true));

        Assert.False(kept.Value.EnableBusinessPartners);
        Assert.False(kept.Value.AutoApproveBusinessPartners);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(Guid.NewGuid(), enableBusinessPartners: true, autoApproveBusinessPartners: true));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotFound, unknown.Error!.Code);
    }
}
