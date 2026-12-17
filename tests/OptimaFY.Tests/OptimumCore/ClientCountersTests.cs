using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Roadmap item 18: the eight List-client counters and the feedback table behind one of them. Each counter is
/// defined by what it counts - active forms, CaseEngine's cases, bound partners, their portal users, live
/// reference codes, feedback rows, the last code redemption - an unreachable CaseEngine reads zero rather than
/// failing the row, and the partner portal only collects feedback while the client's switch is on.
/// </summary>
public sealed class ClientCountersTests
{
    /// <summary>A published client that accepts business partners, reference-based registration and feedback.</summary>
    private static async Task<Client> ClientWithSwitchesAsync(OptimumCoreHarness harness)
    {
        var client = await CorporateFixture.PrepareClientAsync(harness);

        var profile = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(
                client.Id,
                new SetClientProfileRequest(
                    EnableReferenceBasedRegistration: true,
                    EnableFeedback: true)));

        Assert.True(profile.IsSuccess, profile.Error?.Message);

        return client;
    }

    private static Task<OptimaFY.Core.Common.Results.Result<ClientReferenceCodeResponse>> IssueAsync(
        OptimumCoreHarness harness,
        Guid clientId,
        string code) =>
        harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .IssueAsync(clientId, new IssueReferenceCodeRequest(code)));

    [Fact]
    public async Task The_counters_count_the_records_each_one_names()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await ClientWithSwitchesAsync(harness);

        // Two live codes and one revoked: the counter counts only the live ones.
        var live = await IssueAsync(harness, client.Id, "SPRING-2026");
        var retired = await IssueAsync(harness, client.Id, "WINTER-2025");

        Assert.True(live.IsSuccess, live.Error?.Message);
        Assert.True(retired.IsSuccess, retired.Error?.Message);

        var revoked = await harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .RevokeAsync(client.Id, retired.Value.Id));

        Assert.True(revoked.IsSuccess, revoked.Error?.Message);

        // The first partner registers with the code: the redemption is what the last-used-at counter reads.
        var viaCode = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: null) with { ReferenceCode = "SPRING-2026" });

        Assert.True(viaCode.IsSuccess, viaCode.Error?.Message);

        // The second partner picks the client from the list and redeems no code.
        var viaList = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(
                    corporateName: "Beta Works",
                    email: "beta@example.com") with
            {
                CorporateRegistrationId = "CR-2020202020",
            });

        Assert.True(viaList.IsSuccess, viaList.Error?.Message);

        // Feedback comes from an active partner only; two rows so the count is not a lucky one.
        var approved = await CorporateFixture.ReviewAsync(harness, viaCode.Value.CorporateId, "active");

        Assert.True(approved.IsSuccess, approved.Error?.Message);

        var ownerId = await CorporateFixture.OwnerIdAsync(harness, viaCode.Value.CorporateId);

        foreach (var rating in new[] { 4, 5 })
        {
            var left = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
                .SubmitAsync(ownerId, new CorporateFeedbackRequest(rating, "Clear and quick.")));

            Assert.True(left.IsSuccess, left.Error?.Message);
        }

        // Three cases: one that closed and two still in flight.
        harness.InFlight.Open(client.ClientCode);
        harness.InFlight.Close(client.ClientCode);
        harness.InFlight.Open(client.ClientCode);
        harness.InFlight.Open(client.ClientCode);

        var counters = await harness.ReadAsync(services => services.GetRequiredService<ClientCounters>()
            .GetAsync(client.Id));

        Assert.True(counters.IsSuccess, counters.Error?.Message);

        // Forms are the client's active adopted checks - what the onboarding fixture adopted.
        var forms = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientCheckDefinitions.CountAsync(row =>
                row.ClientId == client.Id && row.Status == ConfigurationStatus.Active));

        Assert.True(forms > 0);
        Assert.Equal(forms, counters.Value.Forms);
        Assert.Equal(3, counters.Value.Applications);
        Assert.Equal(2, counters.Value.ApplicationsInProgress);
        Assert.Equal(2, counters.Value.BusinessPartners);
        Assert.Equal(2, counters.Value.ClientUsers);
        Assert.Equal(1, counters.Value.ReferenceCodes);
        Assert.Equal(2, counters.Value.Feedback);
        Assert.Equal(OptimumCoreHarness.Now, counters.Value.LastReferenceCodeUsedAt);
    }

    [Fact]
    public async Task An_unreachable_case_engine_reads_zero_applications_and_the_other_counters_still_answer()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await ClientWithSwitchesAsync(harness);

        var issued = await IssueAsync(harness, client.Id, "SPRING-2026");

        Assert.True(issued.IsSuccess, issued.Error?.Message);

        harness.InFlight.Open(client.ClientCode);
        harness.InFlight.Unavailable = true;

        var counters = await harness.ReadAsync(services => services.GetRequiredService<ClientCounters>()
            .GetAsync(client.Id));

        Assert.True(counters.IsSuccess, counters.Error?.Message);
        Assert.Equal(0, counters.Value.Applications);
        Assert.Equal(0, counters.Value.ApplicationsInProgress);

        // Fail-soft, not fail-all: the counters OptimumCore owns still answer.
        Assert.Equal(1, counters.Value.ReferenceCodes);
        Assert.Null(counters.Value.LastReferenceCodeUsedAt);

        var unknown = await harness.ReadAsync(services => services.GetRequiredService<ClientCounters>()
            .GetAsync(Guid.NewGuid()));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotFound, unknown.Error!.Code);
    }

    [Fact]
    public async Task Feedback_is_closed_until_the_client_turns_it_on_and_the_rating_is_validated()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await CorporateFixture.PrepareClientAsync(harness);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        // The switch is off by default: the portal's form is closed, not merely empty.
        var closed = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
            .SubmitAsync(ownerId, new CorporateFeedbackRequest(5, "Great.")));

        Assert.True(closed.IsFailure);
        Assert.Equal(ErrorCodes.CorporateFeedbackClosed, closed.Error!.Code);

        var opened = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(EnableFeedback: true)));

        Assert.True(opened.IsSuccess, opened.Error?.Message);

        var missingRating = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
            .SubmitAsync(ownerId, new CorporateFeedbackRequest(Comment: "No stars.")));

        Assert.True(missingRating.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, missingRating.Error!.Code);
        Assert.True(missingRating.Error.ValidationErrors!.ContainsKey("rating"));

        foreach (var rating in new[] { 0, 6 })
        {
            var outOfRange = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
                .SubmitAsync(ownerId, new CorporateFeedbackRequest(rating)));

            Assert.True(outOfRange.IsFailure);
            Assert.Equal(ErrorCodes.ValidationFailed, outOfRange.Error!.Code);
            Assert.True(outOfRange.Error.ValidationErrors!.ContainsKey("rating"));
        }

        var tooLong = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
            .SubmitAsync(ownerId, new CorporateFeedbackRequest(4, new string('C', 1001))));

        Assert.True(tooLong.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, tooLong.Error!.Code);
        Assert.True(tooLong.Error.ValidationErrors!.ContainsKey("comment"));

        // Nothing stored by any refused submit.
        Assert.Equal(0, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientFeedback.CountAsync()));

        var accepted = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
            .SubmitAsync(ownerId, new CorporateFeedbackRequest(5, "   ")));

        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
        Assert.Equal(client.Id, accepted.Value.ClientId);
        Assert.Equal(5, accepted.Value.Rating);
        Assert.Null(accepted.Value.Comment);
        Assert.Equal(OptimumCoreHarness.Now, accepted.Value.SubmittedAt);

        // The row carries who said it, never a value from the request body.
        var stored = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientFeedback.AsNoTracking().SingleAsync());

        Assert.Equal(corporate.Id, stored.CorporateId);
        Assert.Equal(ownerId, stored.SubmittedByUserId);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.CountAsync(row => row.Action == UserAuditActions.CorporateFeedbackSubmitted));

        Assert.Equal(1, audit);
    }

    [Fact]
    public async Task A_pending_corporate_cannot_leave_feedback()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await CorporateFixture.PrepareClientAsync(harness);
        var opened = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(client.Id, new SetClientProfileRequest(EnableFeedback: true)));

        Assert.True(opened.IsSuccess, opened.Error?.Message);

        var registered = await CorporateFixture.RegisteredAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, registered.Id);

        var refused = await harness.WriteAsync(services => services.GetRequiredService<CorporateFeedback>()
            .SubmitAsync(ownerId, new CorporateFeedbackRequest(3, "Not reviewed yet.")));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotActive, refused.Error!.Code);
        Assert.Equal(0, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientFeedback.CountAsync()));
    }
}
