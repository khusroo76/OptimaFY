using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The three payment methods' draw-down (roadmap item 19, slice 6): <c>wallet_top_up</c> debits the wallet
/// and refuses an insufficient or wrong-currency wallet, <c>monthly_invoice</c> records an unbilled charge,
/// <c>pay_on_submit</c> holds the submission (nothing reaches CaseEngine) until a valid, unique payment
/// reference releases it, and an Active corporate with no payment method is refused.
/// </summary>
public sealed class CorporatePaymentTests
{
    private const string Package = ApplicantCasePortalFixture.PackageCode;

    private static async Task<(OptimumCoreHarness Harness, Corporate Corporate, Guid OwnerId)> ApprovedAsync(
        string paymentMethod)
    {
        var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await CorporateFixture.PrepareClientAsync(harness, ApplicantCasePortalFixture.ClientCode);

        var corporate = await CorporateFixture.ApprovedAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: ApplicantCasePortalFixture.ClientCode),
            paymentMethod);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        return (harness, corporate, ownerId);
    }

    private static CorporateCaseSubmitRequest Request(string email = "huda@example.com") =>
        new("Huda Nasser", email, "966500000333", PackageCode: Package);

    [Fact]
    public async Task Wallet_top_up_debits_the_wallet_and_records_a_paid_charge()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync("wallet_top_up");
        await using var _ = harness;

        var toppedUp = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .TopUpAsync(corporate.Id, new CorporateTopUpRequest(1500m, "SAR")));

        Assert.True(toppedUp.IsSuccess, toppedUp.Error?.Message);

        var submitted = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request()));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        Assert.Equal("submitted", submitted.Value.Status);
        Assert.Equal("wallet_top_up", submitted.Value.PaymentMethod);
        Assert.Equal("paid_wallet", submitted.Value.ChargeStatus);
        Assert.NotNull(submitted.Value.Case);

        var charge = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateCharges.SingleAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal(CorporateChargeStatus.PaidWallet, charge.Status);
        Assert.Equal(submitted.Value.Case!.ReferenceNumber, charge.CaseReference);
        Assert.Equal(submitted.Value.Case.CaseId, charge.CaseId);
        Assert.True(charge.Amount > 0);
        Assert.Equal(charge.Currency, "SAR");
        Assert.NotNull(charge.PaidAt);

        var wallet = await harness.WriteAsync(services => services.GetRequiredService<CorporateDirectory>()
            .GetWalletAsync(ownerId));

        Assert.True(wallet.IsSuccess, wallet.Error?.Message);
        Assert.Equal(1500m - charge.Amount, wallet.Value.Balance);
        Assert.Contains(wallet.Value.Entries, entry =>
            entry.EntryType == nameof(CorporateWalletEntryType.Usage)
            && entry.Reference == submitted.Value.Case.ReferenceNumber
            && entry.SignedAmount == -charge.Amount);
    }

    [Fact]
    public async Task Wallet_top_up_refuses_an_empty_wallet_and_a_wrong_currency()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync("wallet_top_up");
        await using var _ = harness;

        var insufficient = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request()));

        Assert.True(insufficient.IsFailure);
        Assert.Equal(ErrorCodes.CorporateWalletInsufficient, insufficient.Error!.Code);
        Assert.Empty(harness.ApplicantCases.Intakes);

        await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .TopUpAsync(corporate.Id, new CorporateTopUpRequest(1500m, "XYZ")));

        var mismatch = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request()));

        Assert.True(mismatch.IsFailure);
        Assert.Equal(ErrorCodes.CorporateWalletCurrencyMismatch, mismatch.Error!.Code);
        Assert.Empty(harness.ApplicantCases.Intakes);
    }

    [Fact]
    public async Task Monthly_invoice_records_an_unbilled_charge_and_creates_the_case()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync("monthly_invoice");
        await using var _ = harness;

        var submitted = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request()));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        Assert.Equal("monthly_invoice", submitted.Value.PaymentMethod);
        Assert.Equal("unbilled", submitted.Value.ChargeStatus);
        Assert.NotNull(submitted.Value.Case);
        Assert.Single(harness.ApplicantCases.Intakes);

        var charge = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateCharges.SingleAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal(CorporateChargeStatus.Unbilled, charge.Status);
        Assert.Null(charge.PaidAt);
        Assert.Equal(submitted.Value.Case!.ReferenceNumber, charge.CaseReference);

        var entries = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateWalletEntries.CountAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal(0, entries);
    }

    [Fact]
    public async Task Pay_on_submit_holds_the_submission_until_a_valid_payment_reference_releases_it()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync("pay_on_submit");
        await using var _ = harness;

        var held = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request()));

        Assert.True(held.IsSuccess, held.Error?.Message);
        Assert.Equal("awaiting_payment", held.Value.Status);
        Assert.Equal("awaiting_payment", held.Value.ChargeStatus);
        Assert.Null(held.Value.Case);
        Assert.NotNull(held.Value.PendingSubmission);
        Assert.Empty(harness.ApplicantCases.Intakes);
        Assert.Empty(await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.Where(row => row.Email == "huda@example.com").ToArrayAsync()));

        var submissionId = held.Value.PendingSubmission!.SubmissionId;
        Assert.True(held.Value.PendingSubmission.Amount > 0);

        var missingReference = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .PayAsync(ownerId, submissionId, new CorporateSubmissionPaymentRequest(" ")));

        Assert.True(missingReference.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePaymentReferenceInvalid, missingReference.Error!.Code);

        var shortAmount = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .PayAsync(ownerId, submissionId, new CorporateSubmissionPaymentRequest(
                "BANK-001", Amount: held.Value.PendingSubmission.Amount - 1)));

        Assert.True(shortAmount.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, shortAmount.Error!.Code);
        Assert.Empty(harness.ApplicantCases.Intakes);

        var paid = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .PayAsync(ownerId, submissionId, new CorporateSubmissionPaymentRequest("BANK-001")));

        Assert.True(paid.IsSuccess, paid.Error?.Message);
        Assert.Equal("submitted", paid.Value.Status);
        Assert.Equal("pay_on_submit", paid.Value.PaymentMethod);
        Assert.Equal("paid_on_submit", paid.Value.ChargeStatus);
        Assert.NotNull(paid.Value.Case);

        var intake = Assert.Single(harness.ApplicantCases.Intakes);

        Assert.Equal(corporate.Id, intake.SubmittedByCorporateId);
        Assert.Equal(ownerId.ToString("D"), intake.SubmittedByUserId);
        Assert.Equal(CorporateFixture.ContactName, intake.SubmittedByUserName);

        var charge = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateCharges.SingleAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal(CorporateChargeStatus.PaidOnSubmit, charge.Status);
        Assert.Equal("BANK-001", charge.PaymentReference);
        Assert.Equal(paid.Value.Case.CaseId, charge.CaseId);

        var again = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .PayAsync(ownerId, submissionId, new CorporateSubmissionPaymentRequest("BANK-002")));

        Assert.True(again.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, again.Error!.Code);
        Assert.Single(harness.ApplicantCases.Intakes);

        // A second held submission cannot reuse the reference the first one settled with.
        var second = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request("nasser@example.com")));

        var duplicate = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .PayAsync(ownerId, second.Value.PendingSubmission!.SubmissionId,
                new CorporateSubmissionPaymentRequest("BANK-001")));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePaymentReferenceInvalid, duplicate.Error!.Code);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .PayAsync(ownerId, Guid.NewGuid(), new CorporateSubmissionPaymentRequest("BANK-003")));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePendingSubmissionNotFound, unknown.Error!.Code);
    }

    [Fact]
    public async Task An_active_corporate_without_a_payment_method_is_refused_at_submission()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await CorporateFixture.PrepareClientAsync(
            harness,
            ApplicantCasePortalFixture.ClientCode,
            enableBusinessPartners: true,
            autoApproveBusinessPartners: true);

        var corporate = await CorporateFixture.RegisteredAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: ApplicantCasePortalFixture.ClientCode));

        Assert.Equal(CorporateReviewStatus.Active, corporate.ReviewStatus);
        Assert.Null(corporate.PaymentMethod);

        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        var refused = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request()));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePaymentMethodRequired, refused.Error!.Code);
        Assert.Empty(harness.ApplicantCases.Intakes);
    }
}
