using System.Text;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Draft auto-save, validation → acknowledgment → LOA HTML → signature → signed PDF.</summary>
public sealed class ApplicantDraftLifecycleTests
{
    [Fact]
    public async Task Draft_auto_save_numbers_drafts_per_year_and_resumes_the_saved_data()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;

        var first = await ApplicantCasePortalFixture.CreateDraftAsync(harness, applicant.Id);

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal("DRF-042026-ACME-000001", first.Value.DraftNumber);
        Assert.Equal("Draft", first.Value.Status);

        var upload = await ApplicantCasePortalFixture.UploadAsync(harness, applicant.Id, first.Value.DraftNumber);
        var saved = await ApplicantCasePortalFixture.SaveDataAsync(
            harness, applicant.Id, first.Value.DraftNumber, upload.Value.DocumentId);

        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var resumed = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>().GetAsync(applicant.Id, first.Value.DraftNumber));

        Assert.True(resumed.IsSuccess, resumed.Error?.Message);
        var check = Assert.Single(resumed.Value.Data.Checks!);
        Assert.Equal(ApplicantCasePortalFixture.CheckReference, check.CheckReference);
        Assert.Equal(upload.Value.DocumentId, Assert.Single(check.DocumentIds!));
        Assert.Equal("ANNA MARIA ERIKSSON", resumed.Value.Data.Persona!.FullName);

        var second = await ApplicantCasePortalFixture.CreateDraftAsync(harness, applicant.Id);

        Assert.Equal("DRF-042026-ACME-000002", second.Value.DraftNumber);

        var drafts = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>().ListAsync(applicant.Id));

        Assert.Equal(2, drafts.Count);

        var stranger = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>().GetAsync(Guid.NewGuid(), first.Value.DraftNumber));

        Assert.True(stranger.IsFailure);
        Assert.Equal(ErrorCodes.NotFound, stranger.Error!.Code);
    }

    [Fact]
    public async Task Validation_acknowledgment_loa_html_signature_and_signed_pdf_flow_in_order()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;
        var draft = await ApplicantCasePortalFixture.CreateDraftAsync(harness, applicant.Id);

        var empty = await ApplicantCasePortalFixture.ValidateAsync(harness, applicant.Id, draft.Value.DraftNumber);

        Assert.True(empty.IsSuccess, empty.Error?.Message);
        Assert.False(empty.Value.IsValid);
        Assert.Contains("SALARY", empty.Value.Errors.Keys);

        var upload = await ApplicantCasePortalFixture.UploadAsync(harness, applicant.Id, draft.Value.DraftNumber);
        await ApplicantCasePortalFixture.SaveDataAsync(
            harness, applicant.Id, draft.Value.DraftNumber, upload.Value.DocumentId);

        var valid = await ApplicantCasePortalFixture.ValidateAsync(harness, applicant.Id, draft.Value.DraftNumber);

        Assert.True(valid.Value.IsValid);
        Assert.True(valid.Value.QuoteTotal > 0);
        Assert.Equal("SAR", valid.Value.Currency);

        var acknowledgment = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>()
            .GenerateAcknowledgmentAsync(applicant.Id, draft.Value.DraftNumber));

        Assert.True(acknowledgment.IsSuccess, acknowledgment.Error?.Message);
        Assert.Equal(draft.Value.DraftNumber, acknowledgment.Value.DraftNumber);
        Assert.Contains("Salary certificate", acknowledgment.Value.Checks);
        Assert.Equal(ApplicantDrafts.DeclarationText, acknowledgment.Value.Declaration);

        var html = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>()
            .GetLoaHtmlAsync(applicant.Id, draft.Value.DraftNumber));

        Assert.True(html.IsSuccess, html.Error?.Message);
        Assert.Contains("LETTER OF AUTHORISATION", html.Value.Html);
        Assert.False(html.Value.Signed);

        var signed = await ApplicantCasePortalFixture.SignAsync(harness, applicant.Id, draft.Value.DraftNumber);

        Assert.True(signed.IsSuccess, signed.Error?.Message);
        var pdf = Convert.FromBase64String(signed.Value.LoaPdfBase64);

        Assert.True(pdf.Length > 100);
        Assert.Equal("%PDF-1.4", Encoding.ASCII.GetString(pdf, 0, 8));
        Assert.Equal(64, signed.Value.LoaPdfSha256.Length);

        var fetched = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>()
            .GetLoaPdfAsync(applicant.Id, draft.Value.DraftNumber));

        Assert.True(fetched.IsSuccess, fetched.Error?.Message);
        Assert.Equal(signed.Value.LoaPdfSha256, fetched.Value.LoaPdfSha256);
        Assert.Equal(signed.Value.LoaPdfBase64, fetched.Value.LoaPdfBase64);
    }
}
