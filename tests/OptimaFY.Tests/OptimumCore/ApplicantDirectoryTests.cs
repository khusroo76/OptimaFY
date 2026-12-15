using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Lookups;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// What the applicant portal reads before anyone has signed in: the clients the sign-up form offers (only the
/// active, published ones), the identity-document types, and the MRZ scan that fills the form in.
/// </summary>
public sealed class ApplicantDirectoryTests
{
    private static Task<T> DirectoryAsync<T>(OptimumCoreHarness harness, Func<ApplicantDirectory, Task<T>> work) =>
        harness.ReadAsync(services => work(services.GetRequiredService<ApplicantDirectory>()));

    [Fact]
    public async Task The_client_picker_lists_only_active_published_clients()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        await harness.CreateClientAsync("DRAFTCO");

        var clients = await DirectoryAsync(harness, directory => directory.ListClientsAsync());

        var client = Assert.Single(clients);

        Assert.Equal("ACME", client.ClientCode);
        Assert.Equal("Client ACME", client.ClientNameEn);
    }

    [Fact]
    public async Task The_identity_document_type_picker_lists_the_seeded_set()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedReferenceDataAsync();

        var types = await DirectoryAsync(harness, directory => directory.ListIdentityDocumentTypesAsync());

        Assert.Equal(
            ["PASSPORT", "NATIONAL_ID", "RESIDENCE_PERMIT"],
            types.Select(item => item.Code).ToArray());
        Assert.All(types, item => Assert.False(string.IsNullOrWhiteSpace(item.LabelEn)));
    }

    [Fact]
    public async Task The_identity_document_set_is_seeded_once_and_stays_idempotent()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var first = await harness.SeedReferenceDataAsync();
        var second = await harness.SeedReferenceDataAsync();

        Assert.True(first > 0);
        Assert.Equal(0, second);

        var identityRows = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ReferenceDataItems.Where(item => item.SetCode == "identity-document-types").CountAsync());

        Assert.Equal(3, identityRows);
    }

    [Fact]
    public async Task A_scan_of_a_text_plain_payload_answers_the_parsed_fields()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(ApplicantFixture.OtherPersonsMrz));

        var result = await DirectoryAsync(harness, directory => directory.ScanAsync(
            new MrzScanRequest(base64, "text/plain")));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("Td3", result.Value.Format);
        Assert.Equal("L898902C3", result.Value.DocumentNumber);
        Assert.Equal("UTO", result.Value.Nationality);
        Assert.Equal(new DateOnly(1974, 8, 12), result.Value.DateOfBirth);
        Assert.Equal(new DateOnly(2012, 4, 15), result.Value.ExpiryDate);
        Assert.Equal("F", result.Value.Sex);
        Assert.Equal("ANNA MARIA ERIKSSON", result.Value.FullName);
        Assert.True(result.Value.Expired);
    }

    [Fact]
    public async Task A_scan_of_an_explicit_mrz_text_answers_the_same()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await DirectoryAsync(harness, directory => directory.ScanAsync(
            new MrzScanRequest(null, null, ApplicantFixture.OtherPersonsMrz)));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("L898902C3", result.Value.DocumentNumber);
    }

    [Fact]
    public async Task A_scan_of_an_image_without_an_ocr_engine_is_mrz_ocr_unavailable()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var result = await DirectoryAsync(harness, directory => directory.ScanAsync(
            new MrzScanRequest(png, "image/png")));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzOcrUnavailable, result.Error!.Code);
    }

    [Fact]
    public async Task A_scan_of_text_without_a_zone_is_mrz_unreadable_and_an_empty_request_is_validation()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("nothing to see here"));

        var unreadable = await DirectoryAsync(harness, directory => directory.ScanAsync(
            new MrzScanRequest(base64, "text/plain")));

        Assert.True(unreadable.IsFailure);
        Assert.Equal(ErrorCodes.MrzUnreadable, unreadable.Error!.Code);

        var empty = await DirectoryAsync(harness, directory => directory.ScanAsync(new MrzScanRequest()));

        Assert.True(empty.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, empty.Error!.Code);
        Assert.True(empty.Error.ValidationErrors!.ContainsKey("contentBase64"));
    }
}
