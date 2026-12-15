using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The profile and the dashboard. The edit is locked while a case is in flight and fails closed when CaseEngine
/// cannot be read; the dashboard degrades instead, so an outage next door never locks an applicant out of their
/// own page.
/// </summary>
public sealed class ApplicantProfileTests
{
    private static Task<OptimaFY.Core.Common.Results.Result<ApplicantProfileResponse>> UpdateAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        ApplicantProfileUpdateRequest request) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .UpdateAsync(applicantId, request));

    [Fact]
    public async Task Profile_returns_the_identity_the_applicant_signed_up_with()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var profile = await harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .GetAsync(applicant.Id));

        Assert.True(profile.IsSuccess, profile.Error?.Message);
        Assert.Equal("ACME", profile.Value.CustomerId);
        Assert.Equal(ApplicantFixture.Email, profile.Value.Email);
        Assert.Equal("ANNA MARIA", profile.Value.FirstName);
        Assert.Equal("IBRAHIM", profile.Value.FatherName);
        Assert.Equal(new DateOnly(1990, 1, 1), profile.Value.DateOfBirth);
        Assert.Equal("PASSPORT", profile.Value.IdentityDocumentType);
        Assert.Equal(ApplicantFixture.DocumentNumber, profile.Value.IdentityDocumentNumber);
        Assert.Equal(OptimumCoreHarness.Now, profile.Value.RegisteredAt);
    }

    [Fact]
    public async Task Profile_edit_updates_the_fields_normalises_names_and_audits()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var updated = await UpdateAsync(
            harness,
            applicant.Id,
            new ApplicantProfileUpdateRequest(
                FirstName: "Sara",
                LastName: "Ali",
                FatherName: "Omar",
                PhoneNumber: "+966511111111"));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal("SARA ALI", updated.Value.FullName);
        Assert.Equal("SARA", updated.Value.FirstName);
        Assert.Equal("ALI", updated.Value.LastName);
        Assert.Equal("OMAR", updated.Value.FatherName);
        Assert.Equal("+966511111111", updated.Value.PhoneNumber);
        Assert.Equal(OptimumCoreHarness.Now, updated.Value.UpdatedAt);

        var entry = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(row => row.Action == UserAuditActions.ApplicantProfileUpdated));

        Assert.Equal(applicant.Id, entry.ActorId);
    }

    [Fact]
    public async Task Profile_edit_is_locked_while_a_case_is_in_progress()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        harness.ApplicantCases.Open(applicant.Id, "InProgress");

        var result = await UpdateAsync(harness, applicant.Id, new ApplicantProfileUpdateRequest(FirstName: "Sara"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.CaseInProgress, result.Error!.Code);

        var stored = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.SingleAsync(row => row.Id == applicant.Id));

        Assert.Equal("ANNA MARIA ERIKSSON", stored.FullName);
    }

    [Fact]
    public async Task Profile_edit_is_allowed_once_the_case_is_finalised()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        harness.ApplicantCases.Open(applicant.Id, "Finalised");

        var result = await UpdateAsync(harness, applicant.Id, new ApplicantProfileUpdateRequest(FirstName: "Sara"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("SARA", result.Value.FirstName);
    }

    [Fact]
    public async Task Profile_edit_fails_closed_when_case_engine_is_unreachable()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        harness.ApplicantCases.Unavailable = true;

        var result = await UpdateAsync(harness, applicant.Id, new ApplicantProfileUpdateRequest(FirstName: "Sara"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.DependencyUnavailable, result.Error!.Code);
    }

    [Fact]
    public async Task Profile_edit_validates_a_future_date_of_birth_and_an_unknown_gender()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await UpdateAsync(
            harness,
            applicant.Id,
            new ApplicantProfileUpdateRequest(
                DateOfBirth: new DateOnly(2030, 1, 1),
                Gender: "X",
                Nationality: "Saudi"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);

        var errors = result.Error.ValidationErrors!;

        Assert.True(errors.ContainsKey("dateOfBirth"));
        Assert.True(errors.ContainsKey("gender"));
        Assert.True(errors.ContainsKey("nationality"));
    }

    [Fact]
    public async Task Dashboard_lists_the_current_case_status_and_flags_a_case_in_progress()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        harness.ApplicantCases.Open(applicant.Id, "InProgress", "PACK_STANDARD");

        var dashboard = await harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .GetDashboardAsync(applicant.Id));

        Assert.True(dashboard.IsSuccess, dashboard.Error?.Message);
        Assert.True(dashboard.Value.HasCaseInProgress);
        Assert.False(dashboard.Value.CasesUnavailable);
        Assert.Equal(applicant.Id, dashboard.Value.Profile.Id);

        var item = Assert.Single(dashboard.Value.Cases);

        Assert.Equal("InProgress", item.Stage);
        Assert.Equal("PACK_STANDARD", item.PackageCode);
        Assert.True(item.IsOpen);
        Assert.Empty(dashboard.Value.Documents);
    }

    [Fact]
    public async Task Dashboard_degrades_when_case_engine_is_unreachable()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        harness.ApplicantCases.Unavailable = true;

        var dashboard = await harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .GetDashboardAsync(applicant.Id));

        Assert.True(dashboard.IsSuccess, dashboard.Error?.Message);
        Assert.True(dashboard.Value.CasesUnavailable);
        Assert.False(dashboard.Value.HasCaseInProgress);
        Assert.Empty(dashboard.Value.Cases);
        Assert.Equal(ApplicantFixture.Email, dashboard.Value.Profile.Email);
    }

    [Fact]
    public async Task Dashboard_and_profile_for_an_unknown_applicant_are_not_found()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var dashboard = await harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .GetDashboardAsync(Guid.NewGuid()));

        Assert.True(dashboard.IsFailure);
        Assert.Equal(ErrorCodes.ApplicantNotFound, dashboard.Error!.Code);

        var profile = await harness.WriteAsync(services => services.GetRequiredService<ApplicantProfiles>()
            .GetAsync(Guid.NewGuid()));

        Assert.True(profile.IsFailure);
        Assert.Equal(ErrorCodes.ApplicantNotFound, profile.Error!.Code);
    }

    [Theory]
    [InlineData("Finalised", false)]
    [InlineData("HandedToQa", false)]
    [InlineData("Cancelled", false)]
    [InlineData("InProgress", true)]
    [InlineData("Pending", true)]
    [InlineData("Sufficient", true)]
    public void Only_the_three_terminal_stages_close_a_case(string stage, bool isOpen)
    {
        var item = new ApplicantCase(
            Guid.NewGuid(), "FY-1", "ACME", stage, stage, stage, null,
            OptimumCoreHarness.Now, OptimumCoreHarness.Now, null);

        Assert.Equal(isOpen, item.IsOpen);
        Assert.Equal(!isOpen, ApplicantCase.IsTerminal(stage));
    }
}
