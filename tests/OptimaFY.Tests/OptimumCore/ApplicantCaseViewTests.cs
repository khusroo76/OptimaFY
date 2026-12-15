using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Case view, insufficiency document upload, notification history, reminders and payment type.</summary>
public sealed class ApplicantCaseViewTests
{
    [Fact]
    public async Task The_case_view_shows_the_created_case_and_an_insufficiency_upload_is_accepted()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;
        var (draftNumber, _, _) = await ApplicantCasePortalFixture.CompleteDraftAsync(harness, applicant.Id);

        var submitted = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseSubmission>()
            .SubmitAsync(applicant.Id, new SubmitApplicantCaseRequest(draftNumber)));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        var reference = submitted.Value.ReferenceNumber;

        harness.ApplicantCases.Detail = Detail(applicant.Id, reference, insufficiencyReason: null);

        var view = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseService>().GetCaseAsync(applicant.Id, reference));

        Assert.True(view.IsSuccess, view.Error?.Message);
        Assert.Equal(reference, view.Value.ReferenceNumber);
        Assert.Single(view.Value.Documents);
        Assert.False(view.Value.Insufficiency.IsOpen);

        var missingInsufficiency = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseService>().UploadInsufficiencyDocumentAsync(
                applicant.Id,
                reference,
                "SALARY",
                new ApplicantCaseDocumentUploadRequest(
                    null, null, null, "more.pdf", "application/pdf",
                    Convert.ToBase64String(ApplicantCasePortalFixture.SamplePdf))));

        Assert.True(missingInsufficiency.IsFailure);
        Assert.Equal(ErrorCodes.InsufficiencyNotFound, missingInsufficiency.Error!.Code);

        harness.ApplicantCases.Detail = Detail(
            applicant.Id, reference, insufficiencyReason: "Missing bank statement");

        var uploaded = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseService>().UploadInsufficiencyDocumentAsync(
                applicant.Id,
                reference,
                "SALARY",
                new ApplicantCaseDocumentUploadRequest(
                    null, null, null, "more.pdf", "application/pdf",
                    Convert.ToBase64String(ApplicantCasePortalFixture.SamplePdf))));

        Assert.True(uploaded.IsSuccess, uploaded.Error?.Message);
        Assert.Equal("Insufficiency", uploaded.Value.Purpose);
        Assert.Equal(reference, uploaded.Value.CaseReference);

        var wrongCheck = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseService>().UploadInsufficiencyDocumentAsync(
                applicant.Id,
                reference,
                "EDUCATION",
                new ApplicantCaseDocumentUploadRequest(
                    null, null, null, "more.pdf", "application/pdf",
                    Convert.ToBase64String(ApplicantCasePortalFixture.SamplePdf))));

        Assert.True(wrongCheck.IsFailure);
        Assert.Equal(ErrorCodes.IntakeCheckUnresolved, wrongCheck.Error!.Code);

        var outbox = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().OutboxMessages.ToArrayAsync());

        Assert.Contains(
            outbox,
            message => message.Payload.Contains("case.insufficiency-document-uploaded", StringComparison.Ordinal));
    }

    internal static ApplicantCaseDetail Detail(
        Guid applicantId,
        string reference,
        string? insufficiencyReason) => new(
        Guid.NewGuid(),
        reference,
        applicantId.ToString("D"),
        "ANNA MARIA ERIKSSON",
        ApplicantFixture.Email,
        "ANNA MARIA ERIKSSON",
        "InProgress",
        "InProgress",
        "InProgress",
        "agent-1",
        OptimumCoreHarness.Now,
        OptimumCoreHarness.Now,
        OptimumCoreHarness.Now,
        null,
        insufficiencyReason,
        "ACME",
        "PACK_STANDARD",
        500m,
        "SAR",
        [
            new ApplicantCaseCheck(
                "SALARY", "Employment", "Completed", "Completed", "Positive", null,
                OptimumCoreHarness.Now, OptimumCoreHarness.Now),
        ]);
}
