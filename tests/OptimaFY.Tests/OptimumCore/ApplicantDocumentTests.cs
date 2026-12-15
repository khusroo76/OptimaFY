using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Identity-document upload: the same three content types and the same 5 MB cap CaseEngine's intake enforces,
/// the bytes stored with their SHA-256, and a metadata-only list so a dashboard never drags a 5 MB blob across
/// the wire just to say "passport.pdf was uploaded".
/// </summary>
public sealed class ApplicantDocumentTests
{
    private static readonly byte[] SampleBytes = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37];

    private static ApplicantDocumentUploadRequest UploadRequest(
        string? documentType = "PASSPORT",
        string? contentType = "application/pdf",
        string? base64 = null) =>
        new(documentType, "passport.pdf", contentType, base64 ?? Convert.ToBase64String(SampleBytes));

    private static Task<OptimaFY.Core.Common.Results.Result<ApplicantDocumentResponse>> UploadAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        ApplicantDocumentUploadRequest request) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantDocuments>()
            .UploadAsync(applicantId, request));

    [Fact]
    public async Task An_upload_stores_the_bytes_with_their_hash_and_audits()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await UploadAsync(harness, applicant.Id, UploadRequest());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("PASSPORT", result.Value.DocumentType);
        Assert.Equal("passport.pdf", result.Value.FileName);
        Assert.Equal("application/pdf", result.Value.ContentType);
        Assert.Equal(SampleBytes.LongLength, result.Value.SizeBytes);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(SampleBytes)).ToLowerInvariant(),
            result.Value.Sha256);

        var stored = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ApplicantDocuments.SingleAsync(row => row.Id == result.Value.Id));

        Assert.Equal(SampleBytes, stored.Content);
        Assert.Equal(applicant.Id, stored.ApplicantId);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(row => row.Action == UserAuditActions.ApplicantDocumentUploaded));

        Assert.Equal(applicant.Id, audit.ActorId);
    }

    [Fact]
    public async Task The_dashboard_lists_uploaded_documents_as_metadata_only()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        await UploadAsync(harness, applicant.Id, UploadRequest());

        var dashboard = await harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .GetDashboardAsync(applicant.Id));

        var document = Assert.Single(dashboard.Value.Documents);

        Assert.Equal("PASSPORT", document.DocumentType);
        Assert.Equal(SampleBytes.LongLength, document.SizeBytes);
    }

    [Fact]
    public async Task A_content_type_outside_pdf_jpeg_png_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await UploadAsync(
            harness, applicant.Id, UploadRequest(contentType: "application/zip"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.DocumentTypeNotAllowed, result.Error!.Code);
    }

    [Fact]
    public async Task A_document_type_outside_the_identity_set_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await UploadAsync(harness, applicant.Id, UploadRequest(documentType: "PAY_SLIP"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.IdentityDocumentTypeNotAllowed, result.Error!.Code);
    }

    [Fact]
    public async Task An_oversized_document_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        var oversized = new byte[ApplicantDocument.MaxBytes + 1];

        var result = await UploadAsync(
            harness, applicant.Id, UploadRequest(base64: Convert.ToBase64String(oversized)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.DocumentTooLarge, result.Error!.Code);
    }

    [Fact]
    public async Task Invalid_base64_and_missing_fields_answer_field_errors()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var badBase64 = await UploadAsync(harness, applicant.Id, UploadRequest(base64: "not base64 !!"));

        Assert.True(badBase64.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, badBase64.Error!.Code);
        Assert.True(badBase64.Error.ValidationErrors!.ContainsKey("contentBase64"));

        var empty = await UploadAsync(
            harness, applicant.Id, new ApplicantDocumentUploadRequest());

        Assert.True(empty.IsFailure);
        Assert.True(empty.Error!.ValidationErrors!.ContainsKey("documentType"));
        Assert.True(empty.Error.ValidationErrors!.ContainsKey("fileName"));
        Assert.True(empty.Error.ValidationErrors!.ContainsKey("contentBase64"));
    }

    [Fact]
    public async Task An_upload_for_an_unknown_applicant_is_not_found()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await UploadAsync(harness, Guid.NewGuid(), UploadRequest());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ApplicantNotFound, result.Error!.Code);
    }

    [Fact]
    public async Task A_data_uri_prefix_is_stripped_before_decoding()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await UploadAsync(
            harness,
            applicant.Id,
            UploadRequest(base64: "data:application/pdf;base64," + Convert.ToBase64String(SampleBytes)));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(SampleBytes.LongLength, result.Value.SizeBytes);
    }
}
