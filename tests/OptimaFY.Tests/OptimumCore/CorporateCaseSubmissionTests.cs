using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The B2B case submission (roadmap item 19, slice 5): a corporate user submits on behalf of an applicant -
/// the intake carries the corporate, the user and the user's name, and the applicant row is created under the
/// corporate's client; the dashboard cards and rows respect <c>view_all_cases</c>; a pending corporate and a
/// member without <c>create_case</c> are refused; and the IMS Applications tab reads the same aggregate.
/// </summary>
public sealed class CorporateCaseSubmissionTests
{
    private const string Package = ApplicantCasePortalFixture.PackageCode;

    private static async Task<(OptimumCoreHarness Harness, Corporate Corporate, Guid OwnerId)> ApprovedAsync(
        string paymentMethod = "monthly_invoice")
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

    [Fact]
    public async Task A_corporate_user_submits_a_case_on_behalf_of_an_applicant_and_the_intake_carries_the_submitter()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync();
        await using var _ = harness;

        var submitted = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", "966500000333", PackageCode: Package)));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        Assert.Equal("submitted", submitted.Value.Status);
        Assert.Equal("monthly_invoice", submitted.Value.PaymentMethod);
        Assert.Equal("unbilled", submitted.Value.ChargeStatus);
        Assert.NotNull(submitted.Value.Case);
        Assert.Equal(ApplicantCasePortalFixture.ClientCode, submitted.Value.Case!.ClientCode);
        Assert.Equal(ownerId, submitted.Value.Case.SubmittedByUserId);
        Assert.Equal(CorporateFixture.ContactName, submitted.Value.Case.SubmittedByUserName);
        Assert.StartsWith("032026-ACME-", submitted.Value.Case.ReferenceNumber, StringComparison.Ordinal);

        var intake = Assert.Single(harness.ApplicantCases.Intakes);

        Assert.Equal(corporate.Id, intake.SubmittedByCorporateId);
        Assert.Equal(ownerId.ToString("D"), intake.SubmittedByUserId);
        Assert.Equal(CorporateFixture.ContactName, intake.SubmittedByUserName);
        Assert.Equal(ApplicantCasePortalFixture.ClientCode, intake.ClientCode);
        Assert.Equal("Huda Nasser", intake.ApplicantName);
        Assert.Equal("huda@example.com", intake.ApplicantEmail);
        Assert.Equal(Package, intake.PackageCode);

        var applicant = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.SingleAsync(row => row.Email == "huda@example.com"));

        Assert.Equal(applicant.Id.ToString("D"), intake.ApplicantId);
        Assert.Equal("ACME:huda@example.com", applicant.ExternalId);
        Assert.Equal("ACME", applicant.CustomerId);
        Assert.True(applicant.IsActive);

        // A second submission for the same person reuses the applicant row.
        var second = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", PackageCode: Package)));

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(applicant.Id.ToString("D"), second.Value.Case!.ApplicantId);
    }

    [Fact]
    public async Task The_dashboard_cards_filter_and_rows_respect_view_all_cases()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync();
        await using var _ = harness;
        var now = OptimumCoreHarness.Now;

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(corporate.Id, new CorporateMemberRequest(
                "Omar Ali", "omar@alnoor.example", Permissions: [CorporatePermissions.CreateCase])));

        Assert.True(added.IsSuccess, added.Error?.Message);

        var memberId = added.Value.ProId.ToString("D");

        harness.CorporateCases
            .Seed(corporate.Id, "REF-1", "Submitted", "InProgress", ownerId.ToString("D"),
                CorporateFixture.ContactName, "Applicant One", now.AddDays(-3))
            .Seed(corporate.Id, "REF-2", "InProgress", "InProgress", memberId, "Omar Ali",
                "Applicant Two", now.AddDays(-2))
            .Seed(corporate.Id, "REF-3", "Finalised", "Completed", ownerId.ToString("D"),
                CorporateFixture.ContactName, "Applicant Three", now.AddDays(-1));

        var ownerList = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListAsync(ownerId, new CorporateCaseQuery()));

        Assert.True(ownerList.IsSuccess, ownerList.Error?.Message);
        Assert.Equal(3, ownerList.Value.Cards.Total);
        Assert.Equal(1, ownerList.Value.Cards.Pending);
        Assert.Equal(1, ownerList.Value.Cards.InProgress);
        Assert.Equal(1, ownerList.Value.Cards.Closed);
        Assert.Equal(3, ownerList.Value.Rows.Count);
        Assert.Equal(ApplicantCasePortalFixture.ClientCode, ownerList.Value.Rows[0].ClientCode);
        Assert.Equal("Applicant One", ownerList.Value.Rows.Single(row => row.ReferenceNumber == "REF-1").ApplicantName);
        Assert.False(ownerList.Value.Rows.Single(row => row.ReferenceNumber == "REF-3").IsOpen);

        // A member without view_all_cases sees only the case they submitted themselves.
        var memberList = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListAsync(added.Value.ProId, new CorporateCaseQuery()));

        Assert.True(memberList.IsSuccess, memberList.Error?.Message);
        Assert.Equal(1, memberList.Value.Cards.Total);
        Assert.Equal("REF-2", memberList.Value.Rows.Single().ReferenceNumber);
        Assert.Equal("Omar Ali", memberList.Value.Rows.Single().SubmittedByUserName);

        var closed = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListAsync(ownerId, new CorporateCaseQuery(Status: "closed")));

        Assert.True(closed.IsSuccess, closed.Error?.Message);
        Assert.Equal("REF-3", closed.Value.Rows.Single().ReferenceNumber);
        Assert.Equal(3, closed.Value.Cards.Total);

        var keyword = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListAsync(ownerId, new CorporateCaseQuery(Keyword: "REF-2")));

        Assert.True(keyword.IsSuccess, keyword.Error?.Message);
        Assert.Equal("REF-2", keyword.Value.Rows.Single().ReferenceNumber);

        var window = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListAsync(ownerId, new CorporateCaseQuery(From: now.AddDays(-2).AddHours(-1))));

        Assert.True(window.IsSuccess, window.Error?.Message);
        Assert.Equal(2, window.Value.TotalCount);

        var badStatus = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListAsync(ownerId, new CorporateCaseQuery(Status: "lost")));

        Assert.True(badStatus.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, badStatus.Error!.Code);

        // The detail of a case submitted by somebody else is refused without view_all_cases.
        harness.CorporateCases.Detail = DetailFor("REF-1");

        var memberDetail = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .GetAsync(added.Value.ProId, "REF-1"));

        Assert.True(memberDetail.IsFailure);
        Assert.Equal(ErrorCodes.NotFound, memberDetail.Error!.Code);

        var ownerDetail = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .GetAsync(ownerId, "REF-1"));

        Assert.True(ownerDetail.IsSuccess, ownerDetail.Error?.Message);
    }

    [Fact]
    public async Task A_pending_corporate_and_a_member_without_create_case_are_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await CorporateFixture.PrepareClientAsync(harness, ApplicantCasePortalFixture.ClientCode);

        var pending = await CorporateFixture.RegisteredAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: ApplicantCasePortalFixture.ClientCode));
        var pendingOwner = await CorporateFixture.OwnerIdAsync(harness, pending.Id);

        var refusedPending = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(pendingOwner, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", PackageCode: Package)));

        Assert.True(refusedPending.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotActive, refusedPending.Error!.Code);
        Assert.Empty(harness.ApplicantCases.Intakes);

        await CorporateFixture.ReviewAsync(harness, pending.Id, "active", "wallet_top_up");

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(pending.Id, new CorporateMemberRequest(
                "Omar Ali", "omar@alnoor.example", Permissions: [CorporatePermissions.ViewBilling])));

        Assert.True(added.IsSuccess, added.Error?.Message);

        var refusedMember = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(added.Value.ProId, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", PackageCode: Package)));

        Assert.True(refusedMember.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePermissionDenied, refusedMember.Error!.Code);

        var invalid = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(pendingOwner, new CorporateCaseSubmitRequest("Huda Nasser", "not-an-email")));

        Assert.True(invalid.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, invalid.Error!.Code);
    }

    [Fact]
    public async Task The_IMS_applications_tab_lists_every_case_of_the_corporate_with_its_cards()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync();
        await using var _ = harness;

        harness.CorporateCases
            .Seed(corporate.Id, "REF-1", "Submitted", "InProgress", ownerId.ToString("D"),
                CorporateFixture.ContactName, "Applicant One")
            .Seed(corporate.Id, "REF-2", "InProgress", "InProgress", Guid.NewGuid().ToString("D"),
                "Omar Ali", "Applicant Two");

        var listed = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListForImsAsync(corporate.Id, new CorporateCaseQuery()));

        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(2, listed.Value.Cards.Total);
        Assert.Equal(2, listed.Value.Rows.Count);
        Assert.Contains(listed.Value.Rows, row => row.SubmittedByUserName == "Omar Ali");

        var filtered = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .ListForImsAsync(corporate.Id, new CorporateCaseQuery(Status: "pending")));

        Assert.True(filtered.IsSuccess, filtered.Error?.Message);
        Assert.Equal("REF-1", filtered.Value.Rows.Single().ReferenceNumber);

        var summary = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SummaryForImsAsync(corporate.Id));

        Assert.True(summary.IsSuccess, summary.Error?.Message);
        Assert.Equal(2, summary.Value.Total);
        Assert.Equal(1, summary.Value.Pending);
        Assert.Equal(1, summary.Value.InProgress);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SummaryForImsAsync(Guid.NewGuid()));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotFound, unknown.Error!.Code);
    }

    private static ApplicantCaseDetail DetailFor(string referenceNumber) => new(
        Guid.NewGuid(),
        referenceNumber,
        Guid.NewGuid().ToString("D"),
        "Applicant One",
        "one@example.com",
        null,
        "InProgress",
        "InProgress",
        "InProgress",
        null,
        OptimumCoreHarness.Now,
        OptimumCoreHarness.Now,
        OptimumCoreHarness.Now,
        null,
        null,
        ApplicantCasePortalFixture.ClientCode,
        Package,
        null,
        "SAR",
        []);
}
