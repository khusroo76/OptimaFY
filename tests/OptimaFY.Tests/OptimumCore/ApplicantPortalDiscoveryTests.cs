using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Package discovery and per-check document storage with OCR for the applicant portal.</summary>
public sealed class ApplicantPortalDiscoveryTests
{
    [Fact]
    public async Task Packages_lists_the_clients_published_package_and_its_frozen_field_schema()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;

        var list = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantPackageCatalog>().ListAsync(applicant.Id));

        Assert.True(list.IsSuccess, list.Error?.Message);
        var package = Assert.Single(list.Value);
        Assert.Equal(ApplicantCasePortalFixture.PackageCode, package.PackageCode);
        Assert.Equal("SAR", package.Currency);
        Assert.Contains(package.Checks, check => check.CheckCode == ApplicantCasePortalFixture.CheckCode);

        var detail = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantPackageCatalog>()
            .GetAsync(applicant.Id, ApplicantCasePortalFixture.PackageCode));

        Assert.True(detail.IsSuccess, detail.Error?.Message);
        var check = Assert.Single(detail.Value.Checks, item => item.CheckCode == "SALARY");
        Assert.Contains(check.Fields, field => field.Code == "employeeName" && field.Required);
        Assert.Contains("PASSPORT", check.DocumentTypes);

        var unknown = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantPackageCatalog>().GetAsync(applicant.Id, "PACK_GHOST"));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ClientPackageNotFound, unknown.Error!.Code);
    }

    [Fact]
    public async Task An_upload_stores_the_bytes_hashes_them_and_runs_the_ocr_stub()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;
        var draft = await ApplicantCasePortalFixture.CreateDraftAsync(harness, applicant.Id);
        var bytes = Encoding.UTF8.GetBytes(ApplicantFixture.OtherPersonsMrz);

        var uploaded = await ApplicantCasePortalFixture.UploadAsync(
            harness, applicant.Id, draft.Value.DraftNumber, bytes, "passport.pdf");

        Assert.True(uploaded.IsSuccess, uploaded.Error?.Message);
        Assert.Equal(bytes.LongLength, uploaded.Value.SizeBytes);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            uploaded.Value.Sha256);
        Assert.Equal("PASSPORT", uploaded.Value.DetectedDocumentType);
        Assert.False(uploaded.Value.DocumentTypeFlagged);
        Assert.True(uploaded.Value.OcrSucceeded);
        Assert.NotNull(uploaded.Value.ExtractedFields);

        var fetched = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseDocuments>()
            .GetContentAsync(applicant.Id, uploaded.Value.DocumentId));

        Assert.True(fetched.IsSuccess, fetched.Error?.Message);
        Assert.Equal(Convert.ToBase64String(bytes), fetched.Value.ContentBase64);

        var list = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseDocuments>()
            .ListAsync(applicant.Id, draft.Value.DraftNumber));

        Assert.Equal(uploaded.Value.DocumentId, Assert.Single(list).DocumentId);

        var other = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseDocuments>()
            .GetContentAsync(Guid.NewGuid(), uploaded.Value.DocumentId));

        Assert.True(other.IsFailure);
        Assert.Equal(ErrorCodes.IdentityDocumentNotFound, other.Error!.Code);
    }
}
