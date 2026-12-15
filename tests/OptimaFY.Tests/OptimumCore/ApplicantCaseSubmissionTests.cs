using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Submission: B2B skips payment, B2C validates and records the completed payment.</summary>
public sealed class ApplicantCaseSubmissionTests
{
    private static Task<Result<ApplicantCaseCreatedResponse>> SubmitAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string draftNumber,
        ApplicantPaymentDetailsRequest? payment = null) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantCaseSubmission>()
            .SubmitAsync(applicantId, new SubmitApplicantCaseRequest(draftNumber, "ANNA MARIA ERIKSSON", payment)));

    private static ApplicantPaymentDetailsRequest Payment(
        decimal total,
        string currency,
        string reference = "PAY-REF-1") =>
        new(reference, OptimumCoreHarness.Now.AddHours(-1), total, currency,
            ApplicantCasePortalFixture.PackageCode, null, null, 1, total);

    [Fact]
    public async Task A_b2b_submission_creates_the_case_without_a_payment_and_attaches_everything()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;
        var (draftNumber, total, currency) = await ApplicantCasePortalFixture.CompleteDraftAsync(
            harness, applicant.Id);

        var submitted = await SubmitAsync(harness, applicant.Id, draftNumber);

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        var created = submitted.Value;

        Assert.StartsWith("032026-ACME-", created.ReferenceNumber);
        Assert.Equal("PACK_STANDARD", created.PackageCode);
        Assert.Equal(total, created.QuoteTotal);
        Assert.Equal(currency, created.Currency);
        Assert.Equal(PaymentTypes.B2B, created.PaymentType);
        Assert.Null(created.PaymentReference);
        Assert.Null(created.PaymentStatus);
        Assert.True(created.NotificationQueued);

        var intake = Assert.Single(harness.ApplicantCases.Intakes);
        Assert.Equal(ApplicantCasePortalFixture.ClientCode, intake.ClientCode);
        Assert.Equal(ApplicantCasePortalFixture.PackageCode, intake.PackageCode);
        var document = Assert.Single(intake.Documents!);
        Assert.Equal(ApplicantCasePortalFixture.CheckCode, document.CheckCode);
        Assert.Equal(Convert.ToBase64String(ApplicantCasePortalFixture.SamplePdf), document.ContentBase64);
        Assert.NotNull(document.Values);

        var draft = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantDrafts.SingleAsync());

        Assert.Equal(ApplicantDraftStatus.Submitted, draft.Status);
        Assert.Equal(created.ReferenceNumber, draft.CaseReference);

        var storedDocument = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantCaseDocuments.SingleAsync());

        Assert.Equal(created.ReferenceNumber, storedDocument.ApplicationNumber);
        Assert.Equal(created.ReferenceNumber, storedDocument.CaseReference);

        Assert.Equal(0, await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantPayments.CountAsync()));
    }

    [Fact]
    public async Task A_b2c_submission_requires_a_valid_payment_and_records_it_against_the_case()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync(b2c: true);
        await using var _ = harness;
        var (draftNumber, total, currency) = await ApplicantCasePortalFixture.CompleteDraftAsync(
            harness, applicant.Id);

        var missing = await SubmitAsync(harness, applicant.Id, draftNumber);

        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, missing.Error!.Code);
        Assert.Contains("payment", missing.Error.ValidationErrors!.Keys);

        var wrongAmount = await SubmitAsync(
            harness, applicant.Id, draftNumber, Payment(total + 1m, currency));

        Assert.True(wrongAmount.IsFailure);
        Assert.Contains("amount", wrongAmount.Error!.ValidationErrors!.Keys);

        var stale = await SubmitAsync(
            harness,
            applicant.Id,
            draftNumber,
            new ApplicantPaymentDetailsRequest("PAY-OLD", OptimumCoreHarness.Now.AddDays(-8), total, currency));

        Assert.True(stale.IsFailure);
        Assert.Contains("paidAt", stale.Error!.ValidationErrors!.Keys);

        var submitted = await SubmitAsync(harness, applicant.Id, draftNumber, Payment(total, currency));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        Assert.Equal("PAY-REF-1", submitted.Value.PaymentReference);
        Assert.Equal("Recorded", submitted.Value.PaymentStatus);

        var payment = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantPayments.SingleAsync());

        Assert.Equal(ApplicantPaymentStatus.Recorded, payment.Status);
        Assert.Equal(submitted.Value.ReferenceNumber, payment.CaseReference);
        Assert.Equal(total, payment.Amount);
        Assert.Equal(currency, payment.Currency);
        Assert.Equal(ApplicantCasePortalFixture.PackageCode, payment.PackageCode);
    }
}
