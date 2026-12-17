using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The corporate invoices and the Finance dashboard (roadmap item 19, slice 7): generation collects the
/// period's unbilled charges into one invoice (a second run finds nothing left to bill), Finance marking it
/// paid moves the summary's outstanding figures, and the portal's billing reads are gated on
/// <c>view_billing</c>.
/// </summary>
public sealed class CorporateInvoiceTests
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

    private static CorporateCaseSubmitRequest Request(string email) =>
        new("Huda Nasser", email, "966500000333", PackageCode: Package);

    [Fact]
    public async Task Invoice_generation_collects_the_periods_unbilled_charges_and_a_second_run_bills_nothing()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync("monthly_invoice");
        await using var _ = harness;

        var first = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request("huda@example.com")));
        var second = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request("nasser@example.com")));

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.True(second.IsSuccess, second.Error?.Message);

        var generated = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .GenerateAsync(corporate.Id, new CorporateInvoiceGenerateRequest("2026-04")));

        Assert.True(generated.IsSuccess, generated.Error?.Message);
        Assert.Equal("INV-042026-000001", generated.Value.InvoiceNumber);
        Assert.Equal("2026-04", generated.Value.Period);
        Assert.Equal("issued", generated.Value.Status);
        Assert.Equal("SAR", generated.Value.Currency);
        Assert.NotNull(generated.Value.Lines);
        Assert.Equal(2, generated.Value.Lines!.Count);
        Assert.Contains(generated.Value.Lines, line => line.CaseReference == first.Value.Case!.ReferenceNumber);

        var charges = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateCharges.Where(charge => charge.CorporateId == corporate.Id).ToArrayAsync());

        Assert.All(charges, charge => Assert.Equal(CorporateChargeStatus.Invoiced, charge.Status));
        Assert.All(charges, charge => Assert.Equal(generated.Value.Id, charge.InvoiceId));
        Assert.Equal(generated.Value.Total, charges.Sum(charge => charge.Amount));

        var again = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .GenerateAsync(corporate.Id, new CorporateInvoiceGenerateRequest("2026-04")));

        Assert.True(again.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, again.Error!.Code);

        var count = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateInvoices.CountAsync(invoice => invoice.CorporateId == corporate.Id));

        Assert.Equal(1, count);

        var badPeriod = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .GenerateAsync(corporate.Id, new CorporateInvoiceGenerateRequest("April 2026")));

        Assert.True(badPeriod.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, badPeriod.Error!.Code);
    }

    [Fact]
    public async Task Paying_an_invoice_moves_the_billing_summary_and_the_portal_reads_need_view_billing()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync("monthly_invoice");
        await using var _ = harness;

        var submitted = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, Request("huda@example.com")));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);

        var generated = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .GenerateAsync(corporate.Id, new CorporateInvoiceGenerateRequest()));

        Assert.True(generated.IsSuccess, generated.Error?.Message);

        var before = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .SummaryAsync(ownerId));

        Assert.True(before.IsSuccess, before.Error?.Message);
        Assert.Equal(generated.Value.Total, before.Value.OutstandingTotal);
        Assert.Equal(1, before.Value.OutstandingInvoices);
        Assert.Equal(generated.Value.Total, before.Value.MonthToDateSpend);
        Assert.Equal(0m, before.Value.WalletBalance);

        var listed = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .ListInvoicesAsync(ownerId, "issued", new PageRequest(1, 25)));

        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(1, listed.Value.TotalCount);
        Assert.Null(listed.Value.Items.Single().Lines);

        var detail = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .GetInvoiceAsync(ownerId, generated.Value.Id));

        Assert.True(detail.IsSuccess, detail.Error?.Message);
        Assert.Single(detail.Value.Lines!);

        var paid = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .PayAsync(corporate.Id, generated.Value.Id, new CorporateInvoicePaymentRequest("BANK-900", Notes: "Paid by transfer.")));

        Assert.True(paid.IsSuccess, paid.Error?.Message);
        Assert.Equal("paid", paid.Value.Status);
        Assert.Equal("BANK-900", paid.Value.PaymentReference);
        Assert.NotNull(paid.Value.PaidAt);

        var after = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .SummaryAsync(ownerId));

        Assert.True(after.IsSuccess, after.Error?.Message);
        Assert.Equal(0m, after.Value.OutstandingTotal);
        Assert.Equal(0, after.Value.OutstandingInvoices);

        var paidAgain = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .PayAsync(corporate.Id, generated.Value.Id, new CorporateInvoicePaymentRequest("BANK-901")));

        Assert.True(paidAgain.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, paidAgain.Error!.Code);

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(corporate.Id, new CorporateMemberRequest("Omar Ali", "omar@alnoor.example")));

        Assert.True(added.IsSuccess, added.Error?.Message);

        var refused = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .SummaryAsync(added.Value.ProId));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePermissionDenied, refused.Error!.Code);

        await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(
                corporate.Id,
                added.Value.ProId,
                new CorporateMemberUpdateRequest(Permissions: [CorporatePermissions.ViewBilling])));

        var allowed = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .ListInvoicesAsync(added.Value.ProId, null, new PageRequest(1, 25)));

        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
        Assert.Equal(1, allowed.Value.TotalCount);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<CorporateBilling>()
            .ListForImsAsync(Guid.NewGuid(), null, new PageRequest(1, 25)));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotFound, unknown.Error!.Code);
    }
}
