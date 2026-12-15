using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Payment reference uniqueness, rejection on a refused case and the same-reference retry.</summary>
public sealed class ApplicantPaymentRetryTests
{
    private static Task<Result<ApplicantCaseCreatedResponse>> SubmitAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string draftNumber,
        ApplicantPaymentDetailsRequest payment) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantCaseSubmission>()
            .SubmitAsync(applicantId, new SubmitApplicantCaseRequest(draftNumber, null, payment)));

    [Fact]
    public async Task A_refused_case_rejects_the_payment_allows_a_retry_and_refuses_reuse_after_success()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync(b2c: true);
        await using var _ = harness;
        var (draftNumber, total, currency) = await ApplicantCasePortalFixture.CompleteDraftAsync(
            harness, applicant.Id);
        var payment = new ApplicantPaymentDetailsRequest(
            "PAY-REF-9", OptimumCoreHarness.Now.AddHours(-1), total, currency);

        harness.ApplicantCases.RefuseIntake = true;

        var refused = await SubmitAsync(harness, applicant.Id, draftNumber, payment);

        Assert.True(refused.IsFailure);

        var rejected = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantPayments.SingleAsync());

        Assert.Equal(ApplicantPaymentStatus.Rejected, rejected.Status);
        Assert.Null(rejected.CaseReference);
        Assert.NotNull(rejected.RejectionReason);

        harness.ApplicantCases.RefuseIntake = false;

        var retried = await SubmitAsync(harness, applicant.Id, draftNumber, payment);

        Assert.True(retried.IsSuccess, retried.Error?.Message);

        var recorded = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantPayments.SingleAsync());

        Assert.Equal(rejected.Id, recorded.Id);
        Assert.Equal(ApplicantPaymentStatus.Recorded, recorded.Status);
        Assert.Equal(retried.Value.ReferenceNumber, recorded.CaseReference);

        var actions = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantActivities
            .Select(activity => activity.Action).ToArrayAsync());

        Assert.Contains(ApplicantActivityActions.PaymentRejected, actions);
        Assert.Contains(ApplicantActivityActions.PaymentRecorded, actions);

        var (secondDraft, _, _) = await ApplicantCasePortalFixture.CompleteDraftAsync(harness, applicant.Id);
        var reused = await SubmitAsync(harness, applicant.Id, secondDraft, payment);

        Assert.True(reused.IsFailure);
        Assert.Equal(ErrorCodes.Conflict, reused.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(reused.Error.Code));
    }
}
