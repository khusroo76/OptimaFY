using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Shared steps for the applicant case-creation suites: a ready published client and a signed draft.</summary>
internal static class ApplicantCasePortalFixture
{
    public const string ClientCode = "ACME";
    public const string PackageCode = "PACK_STANDARD";
    public const string CheckCode = "SALARY";
    public const string CheckReference = "CHK-0001";

    public static readonly byte[] SamplePdf = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37];

    public static async Task<(OptimumCoreHarness Harness, Applicant Applicant, Client Client)> ReadyAsync(bool b2c = false)
    {
        var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        var client = await ReadClientAsync(harness);

        if (b2c)
        {
            var updated = await harness.WriteAsync(services =>
                services.GetRequiredService<ClientAdmin>().SetPaymentTypeAsync(client.Id, PaymentTypes.B2C));

            Assert.True(updated.IsSuccess, updated.Error?.Message);
            client = await ReadClientAsync(harness);
        }

        return (harness, applicant, client);
    }

    public static Task<Client> ReadClientAsync(OptimumCoreHarness harness) =>
        harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Clients.SingleAsync(client => client.ClientCode == ClientCode));

    public static Task<Result<ApplicantDraftResponse>> CreateDraftAsync(
        OptimumCoreHarness harness,
        Guid applicantId) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantDrafts>()
            .SaveAsync(applicantId, new SaveApplicantDraftRequest(PackageCode: PackageCode)));

    public static Task<Result<ApplicantCaseDocumentResponse>> UploadAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string draftNumber,
        byte[]? content = null,
        string fileName = "salary.pdf",
        string contentType = "application/pdf") =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantCaseDocuments>()
            .UploadAsync(applicantId, new ApplicantCaseDocumentUploadRequest(
                draftNumber,
                CheckReference,
                CheckCode,
                fileName,
                contentType,
                Convert.ToBase64String(content ?? SamplePdf))));

    public static ApplicantDraftData Data(Guid documentId, string employeeName = "ANNA MARIA ERIKSSON") => new(
        new ApplicantDraftPersona("ANNA MARIA ERIKSSON", "applicant@example.com", "966500000000"),
        null,
        [
            new ApplicantDraftCheck(
                CheckReference,
                CheckCode,
                new Dictionary<string, JsonElement>
                {
                    ["employeeName"] = JsonSerializer.SerializeToElement(employeeName),
                },
                [documentId]),
        ]);

    public static Task<Result<ApplicantDraftResponse>> SaveDataAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string draftNumber,
        Guid documentId) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantDrafts>()
            .SaveAsync(applicantId, new SaveApplicantDraftRequest(
                draftNumber, PackageCode, null, Data(documentId))));

    public static Task<Result<ApplicantDraftValidationResponse>> ValidateAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string draftNumber) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantDrafts>()
            .ValidateAsync(applicantId, draftNumber));

    public static Task<Result<ApplicantSignatureResponse>> SignAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string draftNumber) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantDrafts>()
            .SignAsync(applicantId, draftNumber, new ApplicantSignatureRequest("ANNA MARIA ERIKSSON")));

    /// <summary>Draft → document → data → validate → sign; returns the draft number and its resolved quote.</summary>
    public static async Task<(string DraftNumber, decimal Total, string Currency)> CompleteDraftAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        bool sign = true)
    {
        var draft = await CreateDraftAsync(harness, applicantId);

        Assert.True(draft.IsSuccess, draft.Error?.Message);

        var upload = await UploadAsync(harness, applicantId, draft.Value.DraftNumber);

        Assert.True(upload.IsSuccess, upload.Error?.Message);

        var saved = await SaveDataAsync(harness, applicantId, draft.Value.DraftNumber, upload.Value.DocumentId);

        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var validation = await ValidateAsync(harness, applicantId, draft.Value.DraftNumber);

        Assert.True(validation.IsSuccess, validation.Error?.Message);
        Assert.True(
            validation.Value.IsValid,
            string.Join("; ", validation.Value.Errors.Select(pair => $"{pair.Key}: {string.Join(", ", pair.Value)}")));

        if (sign)
        {
            var signed = await SignAsync(harness, applicantId, draft.Value.DraftNumber);

            Assert.True(signed.IsSuccess, signed.Error?.Message);
        }

        return (draft.Value.DraftNumber, validation.Value.QuoteTotal, validation.Value.Currency);
    }
}
