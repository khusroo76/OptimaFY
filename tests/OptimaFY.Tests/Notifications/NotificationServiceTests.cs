using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Time;
using OptimaFY.NotificationEngine.Application;
using OptimaFY.NotificationEngine.Channels;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;
using OptimaFY.NotificationEngine.Templates;
using Xunit;

namespace OptimaFY.Tests.Notifications;

/// <summary>
/// Exercises the send path against the real EF model (in-memory provider): template resolution, rendering,
/// the persisted message, the transport call and the outcome event.
/// </summary>
public sealed class NotificationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private sealed class RecordingSender : INotificationSender
    {
        public NotificationChannel Channel { get; init; } = NotificationChannel.Email;

        public List<NotificationMessage> Sent { get; } = [];

        public Exception? Failure { get; init; }

        public Task<SendOutcome> SendAsync(NotificationMessage message, CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Sent.Add(message);

            return Task.FromResult(new SendOutcome($"provider-{Sent.Count}"));
        }
    }

    private static (NotificationService Service, NotificationDbContext Db, RecordingSender Sender) Create(
        bool seedTemplate = true,
        Exception? senderFailure = null)
    {
        var db = new NotificationDbContext(
            new DbContextOptionsBuilder<NotificationDbContext>()
                .UseInMemoryDatabase($"notification-engine-{Guid.NewGuid():N}")
                .Options);

        if (seedTemplate)
        {
            db.Templates.Add(NotificationTemplate.Create(
                "case.submitted",
                NotificationChannel.Email,
                "Case {{referenceNumber}} received",
                "Dear {{applicantName}}, we received case {{referenceNumber}}.",
                Now));

            db.SaveChanges();
        }

        var sender = new RecordingSender { Failure = senderFailure };

        var service = new NotificationService(
            db,
            new FixedSystemClock(Now),
            new NotificationChannelRouter([sender]),
            Options.Create(new NotificationOptions()),
            NullLogger<NotificationService>.Instance);

        return (service, db, sender);
    }

    private static NotificationRequestCommand Command(
        string? locale = null,
        Dictionary<string, string?>? data = null,
        string? subject = null,
        string? body = null) =>
        new(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "applicant-42",
            "katherine@example.com",
            NotificationChannel.Email,
            "case.submitted",
            data ?? new Dictionary<string, string?>
            {
                ["referenceNumber"] = "FY-260302-0001",
                ["applicantName"] = "Katherine Johnson",
            },
            locale,
            subject,
            body);

    [Fact]
    public async Task Send_renders_the_active_template_and_marks_the_message_sent()
    {
        var (service, db, sender) = Create();

        var result = await service.SendAsync(Command());

        Assert.True(result.IsSuccess, result.Error?.Message);

        var response = result.Value;
        Assert.Equal(NotificationStatus.Sent, response.Status);
        Assert.Equal("Case FY-260302-0001 received", response.Subject);
        Assert.Equal("Dear Katherine Johnson, we received case FY-260302-0001.", response.Body);
        Assert.NotNull(response.TemplateId);
        Assert.Equal("provider-1", response.ProviderMessageId);
        Assert.Equal(1, response.Attempts);

        var stored = await db.Messages.SingleAsync();
        Assert.Equal(NotificationStatus.Sent, stored.Status);
        Assert.Equal(Now, stored.SentAt);

        var dispatched = Assert.Single(sender.Sent);
        Assert.Equal(stored.Id, dispatched.Id);

        var published = await db.OutboxMessages.SingleAsync();
        Assert.Equal("notification.sent", published.EventType);
    }

    [Fact]
    public async Task Send_falls_back_to_english_when_the_requested_locale_is_missing()
    {
        var (service, _, _) = Create();

        var result = await service.SendAsync(Command(locale: "ar"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("Case FY-260302-0001 received", result.Value.Subject);
    }

    [Fact]
    public async Task Send_prefers_the_translation_when_it_exists()
    {
        var (service, db, _) = Create();

        db.Templates.Add(NotificationTemplate.Create(
            "case.submitted",
            NotificationChannel.Email,
            "تم استلام الطلب {{referenceNumber}}",
            "عزيزنا {{applicantName}}، تم استلام طلبك {{referenceNumber}}.",
            Now,
            "ar"));

        await db.SaveChangesAsync();

        var result = await service.SendAsync(Command(locale: "AR"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("تم استلام الطلب FY-260302-0001", result.Value.Subject);
    }

    [Fact]
    public async Task Send_records_a_missing_template_and_retry_succeeds_once_it_exists()
    {
        var (service, db, sender) = Create(seedTemplate: false);

        var failed = await service.SendAsync(Command());

        Assert.True(failed.IsFailure);
        Assert.Equal(ErrorCodes.NotificationTemplateMissing, failed.Error?.Code);
        Assert.Empty(sender.Sent);

        var pending = await db.Messages.SingleAsync();
        Assert.Equal(NotificationStatus.Failed, pending.Status);
        Assert.Equal(0, pending.Attempts);
        Assert.Equal("notification.failed", (await db.OutboxMessages.SingleAsync()).EventType);

        db.Templates.Add(NotificationTemplate.Create(
            "case.submitted",
            NotificationChannel.Email,
            "Case {{referenceNumber}} received",
            "Dear {{applicantName}}, we received case {{referenceNumber}}.",
            Now));

        await db.SaveChangesAsync();

        var retried = await service.RetryAsync(pending.Id);

        Assert.True(retried.IsSuccess, retried.Error?.Message);
        Assert.Equal(NotificationStatus.Sent, retried.Value.Status);
        Assert.Equal("Dear Katherine Johnson, we received case FY-260302-0001.", retried.Value.Body);
        Assert.Single(sender.Sent);
    }

    [Fact]
    public async Task Send_uses_the_pre_rendered_body_only_when_no_template_exists()
    {
        var (service, _, sender) = Create(seedTemplate: false);

        var result = await service.SendAsync(Command(subject: "Already written", body: "Pre-rendered body"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("Already written", result.Value.Subject);
        Assert.Equal("Pre-rendered body", result.Value.Body);
        Assert.Null(result.Value.TemplateId);
        Assert.Single(sender.Sent);
    }

    [Fact]
    public async Task Callers_cannot_override_the_engine_tokens()
    {
        var (service, db, _) = Create(seedTemplate: false);

        db.Templates.Add(NotificationTemplate.Create(
            "case.submitted",
            NotificationChannel.Email,
            "For {{recipient}}",
            "Recipient {{recipient}} of case {{caseId}}.",
            Now));

        await db.SaveChangesAsync();

        var result = await service.SendAsync(Command(
            data: new Dictionary<string, string?>
            {
                ["recipient"] = "attacker@example.com",
                ["caseId"] = "00000000-0000-0000-0000-000000000000",
            }));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("For katherine@example.com", result.Value.Subject);
        Assert.Equal(
            "Recipient katherine@example.com of case 11111111-1111-1111-1111-111111111111.",
            result.Value.Body);
    }

    [Fact]
    public async Task Provider_failure_is_published_and_written_to_the_message()
    {
        var (service, db, _) = Create(senderFailure: new InvalidOperationException("smtp is down"));

        var result = await service.SendAsync(Command());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(NotificationStatus.Failed, result.Value.Status);
        Assert.Equal("smtp is down", result.Value.LastError);

        var stored = await db.Messages.SingleAsync();
        Assert.Equal(1, stored.Attempts);
        Assert.Null(stored.SentAt);
        Assert.Equal("notification.failed", (await db.OutboxMessages.SingleAsync()).EventType);
    }

    [Fact]
    public async Task Retry_rejects_a_message_that_was_already_sent()
    {
        var (service, _, _) = Create();

        var sent = await service.SendAsync(Command());
        var retried = await service.RetryAsync(sent.Value.Id);

        Assert.True(retried.IsFailure);
        Assert.Equal(ErrorCodes.NotificationNotRetryable, retried.Error?.Code);
    }

    [Fact]
    public async Task A_request_without_a_recipient_is_rejected_before_anything_is_written()
    {
        var (service, db, sender) = Create();

        var result = await service.SendAsync(Command() with { Recipient = "  " });

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error?.Code);
        Assert.Empty(sender.Sent);
        Assert.Empty(db.Messages);
    }
}
