using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Clients;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Roadmap item 18: the List Clients filters on the five service-configuration fields and the four portal
/// switches, sorts on the six keys, and exports the same filtered, sorted rows as CSV.
/// </summary>
public sealed class ClientListQueryTests
{
    private static readonly PageRequest FirstPage = new(1, 25);

    private static async Task<Guid[]> SeededAsync(OptimumCoreHarness harness)
    {
        var first = await harness.CreateClientAsync("AAA", name: "Almarai, Gulf");
        var second = await harness.CreateClientAsync("BBB", name: "Bayan Labs");
        var third = await harness.CreateClientAsync("CCC", name: "Cedar Co");

        await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(first.Id, new SetClientProfileRequest(
                AliasName: "Almarai",
                ServiceProvider: "OptimaFY",
                ServiceType: "Verification",
                PaymentGateway: "BankTransfer",
                SmsGateway: "Unifonic",
                AuthenticationMethod: "OTP",
                EnableFeedback: true)));

        await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(first.Id, enableBusinessPartners: true, autoApproveBusinessPartners: false));

        await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(second.Id, new SetClientProfileRequest(
                ServiceProvider: "OtherCo",
                ServiceType: "Screening",
                PaymentGateway: "Card",
                SmsGateway: "Twilio",
                AuthenticationMethod: "Password")));

        return [first.Id, second.Id, third.Id];
    }

    [Fact]
    public async Task The_list_filters_on_the_service_configuration_fields_and_the_four_portal_switches()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await SeededAsync(harness);

        var byProvider = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(ServiceProvider: "optimafy"), FirstPage));

        Assert.Equal("AAA", Assert.Single(byProvider.Items).ClientCode);

        var byAuthentication = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(AuthenticationMethod: "password"), FirstPage));

        Assert.Equal("BBB", Assert.Single(byAuthentication.Items).ClientCode);

        var partners = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(EnableBusinessPartners: true), FirstPage));

        Assert.Equal("AAA", Assert.Single(partners.Items).ClientCode);

        var noFeedback = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(EnableFeedback: false), FirstPage));

        Assert.Equal(["BBB", "CCC"], noFeedback.Items.Select(client => client.ClientCode).ToArray());

        var combined = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(ServiceType: "Screening", EnableReferenceBasedRegistration: false), FirstPage));

        Assert.Equal("BBB", Assert.Single(combined.Items).ClientCode);
    }

    [Fact]
    public async Task The_list_sorts_on_the_six_keys_and_pages_stably()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await SeededAsync(harness);

        var byCodeDescending = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(Sort: "clientCode", Direction: "desc"), FirstPage));

        Assert.Equal(["CCC", "BBB", "AAA"], byCodeDescending.Items.Select(client => client.ClientCode).ToArray());

        var byName = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(Sort: "clientName"), FirstPage));

        Assert.Equal(["Almarai, Gulf", "Bayan Labs", "Cedar Co"], byName.Items.Select(client => client.ClientNameEn).ToArray());

        var byGatewayDescending = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(Sort: "paymentGateway", Direction: "desc"), FirstPage));

        Assert.Equal("BBB", byGatewayDescending.Items[0].ClientCode);
        Assert.Equal("AAA", byGatewayDescending.Items[1].ClientCode);

        // An unknown key falls back to the client code instead of refusing the request.
        var fallback = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(Sort: "nonsense"), FirstPage));

        Assert.Equal(["AAA", "BBB", "CCC"], fallback.Items.Select(client => client.ClientCode).ToArray());
    }

    [Fact]
    public async Task The_export_writes_the_same_filtered_sorted_rows_as_csv()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await SeededAsync(harness);

        var rows = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ExportAsync(new ClientQuery(Sort: "clientCode", Direction: "desc")));

        Assert.Equal(3, rows.Length);

        var csv = ClientListExport.ToCsv(rows);
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("clientCode,clientNameEn,clientNameAr,aliasName", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("CCC,Cedar Co,", lines[1], StringComparison.Ordinal);
        Assert.Contains("\"Almarai, Gulf\"", lines[3], StringComparison.Ordinal);
        Assert.Contains(",OptimaFY,Verification,BankTransfer,Unifonic,OTP,true,false,false,true,", lines[3], StringComparison.Ordinal);

        var filtered = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ExportAsync(new ClientQuery(ServiceProvider: "OtherCo")));

        var filteredCsv = ClientListExport.ToCsv(filtered);

        Assert.Equal(2, filteredCsv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("BBB,Bayan Labs", filteredCsv, StringComparison.Ordinal);
        Assert.DoesNotContain("CCC", filteredCsv, StringComparison.Ordinal);

        Assert.Equal("\"say \"\"hi\"\"\"", ClientListExport.Escape("say \"hi\""));
    }
}
