using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>Draft reminders, notification-history mapping and the per-client payment type.</summary>
public sealed class ApplicantReminderAndPaymentTypeTests
{
    [Fact]
    public async Task Drafts_untouched_for_the_window_get_one_reminder_with_a_resume_link_and_saving_resets_it()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;
        var draft = await ApplicantCasePortalFixture.CreateDraftAsync(harness, applicant.Id);
        var draftNumber = draft.Value.DraftNumber;

        harness.Clock.Advance(TimeSpan.FromHours(25));

        var first = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDraftReminderJob>().RunAsync());

        Assert.Equal(1, first.Sent);
        Assert.Equal(draftNumber, Assert.Single(first.DraftNumbers));

        var row = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantDrafts.SingleAsync());

        Assert.Equal(1, row.ReminderCount);
        Assert.NotNull(row.LastReminderAt);

        var outbox = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().OutboxMessages.ToArrayAsync());

        var reminder = Assert.Single(outbox, message =>
            message.Payload.Contains("case.draft-reminder", StringComparison.Ordinal));

        Assert.Contains(draftNumber, reminder.Payload);
        Assert.Contains($"https://portal.optimafy.local/applications/{draftNumber}", reminder.Payload);

        var tooSoon = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDraftReminderJob>().RunAsync());

        Assert.Equal(0, tooSoon.Sent);

        harness.Clock.Advance(TimeSpan.FromHours(25));

        var second = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDraftReminderJob>().RunAsync());

        Assert.Equal(1, second.Sent);

        var saved = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantDrafts>()
            .SaveAsync(applicant.Id, new SaveApplicantDraftRequest(draftNumber, "PACK_STANDARD")));

        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var reset = await harness.ReadAsync(services => services
            .GetRequiredService<OptimumCoreDbContext>().ApplicantDrafts.SingleAsync());

        Assert.Equal(0, reset.ReminderCount);
        Assert.Null(reset.LastReminderAt);
    }

    [Fact]
    public async Task Notification_history_maps_delivery_states_and_fails_when_the_engine_is_unreachable()
    {
        var (harness, applicant, _) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;

        foreach (var status in new[] { "Sent", "Failed", "Abandoned", "Pending" })
        {
            harness.Notifications.Records.Add(new ApplicantNotificationRecord(
                Guid.NewGuid(), null, applicant.Email, "Email", "case.intake-received",
                "Subject", "Body", status, 1, OptimumCoreHarness.Now, null, null));
        }

        var history = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseService>().ListNotificationsAsync(applicant.Id));

        Assert.True(history.IsSuccess, history.Error?.Message);
        Assert.Equal(
            ["Delivered", "Failed", "Failed", "Pending"],
            history.Value.Select(item => item.DeliveryStatus).ToArray());

        harness.Notifications.Unavailable = true;

        var unavailable = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantCaseService>().ListNotificationsAsync(applicant.Id));

        Assert.True(unavailable.IsFailure);
        Assert.Equal(ErrorCodes.DependencyUnavailable, unavailable.Error!.Code);
    }

    [Fact]
    public async Task Payment_type_defaults_to_b2b_is_configurable_and_shows_on_the_dashboard()
    {
        var (harness, applicant, client) = await ApplicantCasePortalFixture.ReadyAsync();
        await using var _ = harness;

        var before = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantProfiles>().GetDashboardAsync(applicant.Id));

        Assert.True(before.IsSuccess, before.Error?.Message);
        Assert.Equal("B2B", before.Value.PaymentType);

        var updated = await harness.WriteAsync(services => services
            .GetRequiredService<ClientAdmin>().SetPaymentTypeAsync(client.Id, "B2C"));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal("B2C", updated.Value.PaymentType);

        var invalid = await harness.WriteAsync(services => services
            .GetRequiredService<ClientAdmin>().SetPaymentTypeAsync(client.Id, "X"));

        Assert.True(invalid.IsFailure);
        Assert.Contains("paymentType", invalid.Error!.ValidationErrors!.Keys);

        var after = await harness.WriteAsync(services => services
            .GetRequiredService<ApplicantProfiles>().GetDashboardAsync(applicant.Id));

        Assert.Equal("B2C", after.Value.PaymentType);
    }
}
