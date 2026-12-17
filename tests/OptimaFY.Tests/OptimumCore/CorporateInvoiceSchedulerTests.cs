using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The monthly invoice sweep (roadmap item 19, slice 11): on or after the issue day the previous UTC month
/// is billed for every Active monthly-invoice corporate with unbilled charges - through the same generation
/// Finance triggers by hand - a second tick bills nothing, and a switched-off or early sweep does nothing.
/// </summary>
public sealed class CorporateInvoiceSchedulerTests
{
    private const string Package = ApplicantCasePortalFixture.PackageCode;

    private static readonly DateTimeOffset MidMarch = new(2026, 3, 16, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset AprilFirst = new(2026, 4, 1, 0, 5, 0, TimeSpan.Zero);

    private static async Task<(OptimumCoreHarness Harness, Corporate Corporate, Guid OwnerId)>
        MarchCorporateAsync()
    {
        var harness = await OptimumCoreHarness.CreateAsync(
            authOptions: CorporateFixture.DevOptions, now: MidMarch);
        await ApplicantFixture.PrepareAsync(harness);
        await CorporateFixture.PrepareClientAsync(harness, ApplicantCasePortalFixture.ClientCode);

        var corporate = await CorporateFixture.ApprovedAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: ApplicantCasePortalFixture.ClientCode),
            "monthly_invoice");
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        return (harness, corporate, ownerId);
    }

    private static Task<OptimaFY.Core.Common.Results.Result<CorporateCaseSubmissionResponse>> SubmitAsync(
        OptimumCoreHarness harness,
        Guid ownerId) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", "966500000333", PackageCode: Package)));

    [Fact]
    public async Task The_sweep_bills_the_previous_month_once_on_or_after_the_issue_day()
    {
        var (harness, corporate, ownerId) = await MarchCorporateAsync();
        await using var _ = harness;

        var submitted = await SubmitAsync(harness, ownerId);

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);

        harness.Clock.UtcNow = AprilFirst;

        var beforeIssueDay = await harness.WriteAsync(services => ActivatorUtilities
            .CreateInstance<CorporateInvoiceSchedulerJob>(
                services, Options.Create(new CorporateInvoiceOptions { IssueDay = 5 }))
            .RunAsync());

        Assert.Equal(0, beforeIssueDay.Issued);

        var untouched = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateCharges.Where(charge => charge.CorporateId == corporate.Id)
            .Select(charge => charge.Status)
            .ToArrayAsync());

        Assert.NotEmpty(untouched);
        Assert.All(untouched, status => Assert.Equal(CorporateChargeStatus.Unbilled, status));

        var first = await harness.WriteAsync(services => services.GetRequiredService<CorporateInvoiceSchedulerJob>()
            .RunAsync());

        Assert.Equal(1, first.Issued);
        Assert.StartsWith("INV-032026-", Assert.Single(first.InvoiceNumbers), StringComparison.Ordinal);

        var invoice = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateInvoices.SingleAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal("2026-03", invoice.Period);
        Assert.Equal(CorporateInvoiceStatus.Issued, invoice.Status);

        var billed = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateCharges.Where(charge => charge.CorporateId == corporate.Id)
            .Select(charge => charge.Status)
            .ToArrayAsync());

        Assert.All(billed, status => Assert.Equal(CorporateChargeStatus.Invoiced, status));

        // The next hourly tick finds the month already billed.
        var again = await harness.WriteAsync(services => services.GetRequiredService<CorporateInvoiceSchedulerJob>()
            .RunAsync());

        Assert.Equal(0, again.Issued);

        var count = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateInvoices.CountAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task A_switched_off_sweep_issues_nothing()
    {
        var (harness, corporate, ownerId) = await MarchCorporateAsync();
        await using var _ = harness;

        var submitted = await SubmitAsync(harness, ownerId);

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);

        harness.Clock.UtcNow = AprilFirst;

        var disabled = await harness.WriteAsync(services => ActivatorUtilities
            .CreateInstance<CorporateInvoiceSchedulerJob>(
                services, Options.Create(new CorporateInvoiceOptions { Enabled = false }))
            .RunAsync());

        Assert.Equal(0, disabled.Issued);

        var invoices = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .CorporateInvoices.CountAsync(row => row.CorporateId == corporate.Id));

        Assert.Equal(0, invoices);
    }
}
