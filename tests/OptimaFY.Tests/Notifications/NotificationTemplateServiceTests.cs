using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Time;
using OptimaFY.NotificationEngine.Application;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;
using Xunit;

namespace OptimaFY.Tests.Notifications;

/// <summary>
/// The catalogue rules the API relies on: normalized identity, one row per (key, channel, locale), wording
/// is editable but identity is not, and previews show exactly what a recipient would read.
/// </summary>
public sealed class NotificationTemplateServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static (NotificationTemplateService Service, NotificationDbContext Db) Create()
    {
        var db = new NotificationDbContext(
            new DbContextOptionsBuilder<NotificationDbContext>()
                .UseInMemoryDatabase($"notification-templates-{Guid.NewGuid():N}")
                .Options);

        return (new NotificationTemplateService(db, new FixedSystemClock(Now)), db);
    }

    private static NotificationTemplateInput Email(string key = "case.submitted", string? locale = null) =>
        new(
            key,
            NotificationChannel.Email,
            "Case {{referenceNumber}}",
            "Dear {{applicantName}}, we received case {{referenceNumber}}.",
            locale);

    [Fact]
    public async Task Create_normalizes_the_key_and_locale_and_lists_the_tokens()
    {
        var (service, _) = Create();

        var result = await service.CreateAsync(Email("  Case.Submitted  ", "EN"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("case.submitted", result.Value.Key);
        Assert.Equal("en", result.Value.Locale);
        Assert.True(result.Value.IsActive);
        Assert.Equal(new[] { "referenceNumber", "applicantName" }, result.Value.Tokens);
    }

    [Fact]
    public async Task Create_rejects_a_second_row_for_the_same_key_channel_and_locale()
    {
        var (service, _) = Create();

        await service.CreateAsync(Email());

        var duplicate = await service.CreateAsync(Email("CASE.SUBMITTED"));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.NotificationTemplateExists, duplicate.Error?.Code);
    }

    [Fact]
    public async Task Create_requires_a_subject_for_email_and_drops_it_for_sms()
    {
        var (service, _) = Create();

        var noSubject = await service.CreateAsync(
            new NotificationTemplateInput("case.submitted", NotificationChannel.Email, " ", "Body"));

        var sms = await service.CreateAsync(
            new NotificationTemplateInput("case.submitted", NotificationChannel.Sms, "Ignored", "Body", null));

        Assert.Equal(ErrorCodes.ValidationFailed, noSubject.Error?.Code);
        Assert.True(sms.IsSuccess, sms.Error?.Message);
        Assert.Null(sms.Value.Subject);
    }

    [Fact]
    public async Task Create_rejects_a_key_that_is_not_a_stable_token()
    {
        var (service, _) = Create();

        var result = await service.CreateAsync(Email("Case Submitted!"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error?.Code);
    }

    [Fact]
    public async Task Create_rejects_an_unknown_channel()
    {
        var (service, _) = Create();

        var result = await service.CreateAsync(
            new NotificationTemplateInput("case.submitted", (NotificationChannel)99, "Subject", "Body"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error?.Code);
    }

    [Fact]
    public async Task Update_changes_the_wording_and_can_deactivate_the_row()
    {
        var (service, db) = Create();

        var created = await service.CreateAsync(Email());

        var updated = await service.UpdateAsync(
            created.Value.Id,
            new NotificationTemplateInput(
                "Case.Submitted",
                NotificationChannel.Email,
                "Updated subject",
                "Updated body",
                "EN",
                IsActive: false));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal("Updated subject", updated.Value.Subject);
        Assert.Equal("Updated body", updated.Value.Body);
        Assert.False(updated.Value.IsActive);

        var stored = await db.Templates.SingleAsync();
        Assert.Equal(Now, stored.UpdatedAt);
        Assert.Equal("case.submitted", stored.Key);
    }

    [Fact]
    public async Task Update_cannot_rename_an_existing_template()
    {
        var (service, _) = Create();

        var created = await service.CreateAsync(Email());

        var renamed = await service.UpdateAsync(
            created.Value.Id,
            new NotificationTemplateInput("case.assigned", NotificationChannel.Email, "Subject", "Body"));

        Assert.True(renamed.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, renamed.Error?.Code);
    }

    [Fact]
    public async Task Update_and_get_report_a_missing_template()
    {
        var (service, _) = Create();

        var missingId = Guid.NewGuid();

        var update = await service.UpdateAsync(
            missingId,
            new NotificationTemplateInput("case.submitted", NotificationChannel.Email, "Subject", "Body"));

        var get = await service.GetAsync(missingId);

        Assert.Equal(ErrorCodes.NotificationTemplateNotFound, update.Error?.Code);
        Assert.Equal(ErrorCodes.NotificationTemplateNotFound, get.Error?.Code);
    }

    [Fact]
    public async Task Preview_renders_with_the_sample_data_and_reports_missing_tokens()
    {
        var (service, _) = Create();

        await service.CreateAsync(Email());

        var preview = await service.PreviewAsync(new NotificationPreviewRequest(
            "CASE.SUBMITTED",
            NotificationChannel.Email,
            null,
            new Dictionary<string, string?> { ["referenceNumber"] = "FY-260302-0001" }));

        Assert.True(preview.IsSuccess, preview.Error?.Message);
        Assert.Equal("Case FY-260302-0001", preview.Value.Subject);
        Assert.Equal("Dear , we received case FY-260302-0001.", preview.Value.Body);
        Assert.Equal(new[] { "applicantName" }, preview.Value.MissingTokens);
        Assert.Equal(preview.Value.Body.Length, preview.Value.Length);
    }

    [Fact]
    public async Task List_filters_by_key_channel_and_activity()
    {
        var (service, _) = Create();

        await service.CreateAsync(Email());
        await service.CreateAsync(new NotificationTemplateInput(
            "case.submitted", NotificationChannel.Sms, null, "SMS body"));

        var retired = await service.CreateAsync(Email("case.assigned"));
        await service.SetActiveAsync(retired.Value.Id, false);

        var active = await service.ListAsync();
        var inactive = await service.ListAsync(includeInactive: true);
        var byKey = await service.ListAsync(key: "CASE.SUBMITTED");
        var smsOnly = await service.ListAsync(channel: NotificationChannel.Sms);

        Assert.Equal(2, active.Count);
        Assert.Equal(3, inactive.Count);
        Assert.Equal(2, byKey.Count);
        Assert.Equal(NotificationChannel.Sms, Assert.Single(smsOnly).Channel);
        Assert.DoesNotContain(active, template => template.Id == retired.Value.Id);
    }
}
