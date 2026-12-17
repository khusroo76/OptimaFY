using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Roadmap item 18: the client profile blocks the Add/Edit Client screen collects - identity, service
/// configuration, the reference-based-registration and feedback switches, the descriptions and the eight
/// branding links. They default empty, an omitted member keeps its value, an empty string clears it, a link
/// must be an absolute http(s) URL, and the write is audited on the client's timeline.
/// </summary>
public sealed class ClientProfileTests
{
    [Fact]
    public async Task The_profile_blocks_round_trip_keep_on_omission_and_clear_on_empty_string()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("PFL");

        var defaulted = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest()));

        Assert.True(defaulted.IsSuccess, defaulted.Error?.Message);
        Assert.Null(defaulted.Value.AliasName);
        Assert.Null(defaulted.Value.UrlName);
        Assert.Null(defaulted.Value.SmsGateway);
        Assert.False(defaulted.Value.EnableReferenceBasedRegistration);
        Assert.False(defaulted.Value.EnableFeedback);
        Assert.Null(defaulted.Value.BaseUrl);

        var set = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(
                AliasName: "Al Noor",
                UrlName: "PFL-B2B",
                ServiceProvider: "OptimaFY",
                ServiceType: "Verification",
                PaymentGateway: "BankTransfer",
                SmsGateway: "Unifonic",
                AuthenticationMethod: "OTP",
                EnableReferenceBasedRegistration: true,
                EnableFeedback: true,
                DescriptionEn: "Identity checks for the Gulf.",
                DescriptionAr: "فحص الهوية في الخليج.",
                BaseUrl: "https://portal.pfl.example",
                HomePageUrl: "https://pfl.example",
                SupportUrl: "https://pfl.example/support",
                AboutUsUrl: "https://pfl.example/about",
                PrivacyPolicyUrl: "https://pfl.example/privacy",
                TermsOfUseUrl: "https://pfl.example/terms",
                PricingUrl: "https://pfl.example/pricing",
                YouTubeUrl: "https://youtube.com/@pfl")));

        Assert.True(set.IsSuccess, set.Error?.Message);
        Assert.Equal("Al Noor", set.Value.AliasName);
        Assert.Equal("PFL-B2B", set.Value.UrlName);
        Assert.Equal("OptimaFY", set.Value.ServiceProvider);
        Assert.Equal("Verification", set.Value.ServiceType);
        Assert.Equal("BankTransfer", set.Value.PaymentGateway);
        Assert.Equal("Unifonic", set.Value.SmsGateway);
        Assert.Equal("OTP", set.Value.AuthenticationMethod);
        Assert.True(set.Value.EnableReferenceBasedRegistration);
        Assert.True(set.Value.EnableFeedback);
        Assert.Equal("فحص الهوية في الخليج.", set.Value.DescriptionAr);
        Assert.Equal("https://portal.pfl.example", set.Value.BaseUrl);
        Assert.Equal("https://youtube.com/@pfl", set.Value.YouTubeUrl);

        // Persisted, not just echoed: the directory re-reads the row.
        var reread = await harness.WriteAsync(services => services.GetRequiredService<ClientDirectory>()
            .GetAsync(client.Id));

        Assert.True(reread.IsSuccess, reread.Error?.Message);
        Assert.Equal("Al Noor", reread.Value.AliasName);
        Assert.Equal("Unifonic", reread.Value.SmsGateway);
        Assert.True(reread.Value.EnableFeedback);
        Assert.Equal("https://pfl.example/terms", reread.Value.TermsOfUseUrl);

        // Omitted members keep their value; an empty string clears the one it names.
        var partial = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(
                UrlName: "PFL-2",
                AliasName: string.Empty,
                EnableFeedback: false)));

        Assert.True(partial.IsSuccess, partial.Error?.Message);
        Assert.Null(partial.Value.AliasName);
        Assert.Equal("PFL-2", partial.Value.UrlName);
        Assert.Equal("OptimaFY", partial.Value.ServiceProvider);
        Assert.False(partial.Value.EnableFeedback);
        Assert.True(partial.Value.EnableReferenceBasedRegistration);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.CountAsync(row => row.Action == UserAuditActions.ClientUpdated));

        Assert.Equal(3, audit);
    }

    [Fact]
    public async Task A_bad_link_or_an_over_long_field_is_a_validation_error_and_stores_nothing()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("PFL");

        var seeded = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(AliasName: "Kept")));

        Assert.True(seeded.IsSuccess, seeded.Error?.Message);

        var badLink = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(
                AliasName: "Replaced",
                BaseUrl: "portal.pfl.example",
                SupportUrl: "javascript:alert(1)")));

        Assert.True(badLink.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, badLink.Error!.Code);
        Assert.True(badLink.Error.ValidationErrors!.ContainsKey("baseUrl"));
        Assert.True(badLink.Error.ValidationErrors.ContainsKey("supportUrl"));

        var tooLong = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(
                AliasName: new string('A', 201),
                DescriptionEn: new string('D', 2001))));

        Assert.True(tooLong.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, tooLong.Error!.Code);
        Assert.True(tooLong.Error.ValidationErrors!.ContainsKey("aliasName"));
        Assert.True(tooLong.Error.ValidationErrors.ContainsKey("descriptionEn"));

        var reread = await harness.WriteAsync(services => services.GetRequiredService<ClientDirectory>()
            .GetAsync(client.Id));

        Assert.Equal("Kept", reread.Value.AliasName);
        Assert.Null(reread.Value.BaseUrl);
        Assert.Null(reread.Value.SupportUrl);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.CountAsync(row => row.Action == UserAuditActions.ClientUpdated));

        Assert.Equal(1, audit);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(Guid.NewGuid(), new SetClientProfileRequest(AliasName: "Nobody")));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotFound, unknown.Error!.Code);
    }
}
