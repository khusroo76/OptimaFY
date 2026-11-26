using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Messaging;
using OptimaFY.InsuffEngine.Persistence;
using Xunit;

namespace OptimaFY.Tests.Insufficiencies;

/// <summary>
/// The dispatcher is the only place where the follow-up plan touches the Communication module. It writes
/// <c>notification.requested</c> rows into the same outbox as the plan, names the channel per attempt, and
/// refuses to pretend a call was made by email (BRD §6.3 / §8).
/// </summary>
public sealed class FollowUpNotificationDispatcherTests
{
    private static readonly DateTimeOffset Monday = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static readonly IWorkingDayCalendar Calendar = new WorkingDayCalendar(new WorkingDayOptions
    {
        TimeZoneId = "UTC",
        WorkingDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"],
        StartTime = "08:00",
        EndTime = "16:00",
        Holidays = [],
    });

    private static readonly FollowUpContact Applicant = new("applicant@example.com", "+966500000001", "ar", "Noura");

    private static InsuffDbContext NewDb() =>
        new(new DbContextOptionsBuilder<InsuffDbContext>()
            .UseInMemoryDatabase($"dispatcher-{Guid.NewGuid():N}")
            .Options);

    private static Insufficiency Raise(
        FollowUpContact? contact = null,
        string? channels = null)
    {
        var policy = new InsufficiencySlaPolicy
        {
            CustomerId = "acme",
            Name = "acme-sla",
            ResponseWindowWorkingDays = InsufficiencyPlan.ResponseWindowWorkingDays,
            Thresholds = new SlaThresholds(9, 13, 17, 21),
            FollowUpChannels = channels ?? InsufficiencyPlan.DefaultChannelPlan,
        };

        return Insufficiency.Raise(
            Guid.NewGuid(), "FY-260302-00001", InsufficiencyType.MissingDocuments,
            "Bank statement missing", "acme", policy, Monday, Calendar, contact ?? Applicant);
    }

    /// <summary>
    /// The engine saves the outbox in the same transaction as the plan; the tests flush explicitly because
    /// there is no service in front of the dispatcher here.
    /// </summary>
    private static async Task<NotificationRequestCommand[]> SentAsync(InsuffDbContext db)
    {
        await db.SaveChangesAsync();

        var rows = await db.OutboxMessages.ToArrayAsync();

        Assert.All(rows, row => Assert.Equal(EventTypes.NotificationRequested, row.EventType));
        Assert.All(rows, row => Assert.Equal(Topics.NotificationCommands, row.Topic));

        return rows
            .Select(row => EventSerializer.Deserialize(row.Payload)?.PayloadAs<NotificationRequestCommand>())
            .Where(command => command is not null)
            .Select(command => command!)
            .ToArray();
    }

    [Fact]
    public async Task The_raise_is_announced_by_email_and_by_sms()
    {
        var db = NewDb();
        var insufficiency = Raise();

        Assert.Equal(2, new FollowUpNotificationDispatcher(db).DispatchRaised(insufficiency, Monday));

        var sent = await SentAsync(db);

        Assert.Equal(FollowUpNotificationDispatcher.EmailChannel, sent[0].Channel);
        Assert.Equal("applicant@example.com", sent[0].Recipient);
        Assert.Equal(FollowUpNotificationDispatcher.SmsChannel, sent[1].Channel);
        Assert.Equal("+966500000001", sent[1].Recipient);

        Assert.All(sent, command =>
        {
            Assert.Equal(FollowUpNotificationDispatcher.RaisedTemplate, command.TemplateKey);
            Assert.Equal("ar", command.Locale);
            Assert.Equal(insufficiency.CaseId, command.CaseId);
            Assert.Equal("Noura", command.Data!["applicantName"]);
            Assert.Equal("Bank statement missing", command.Data!["missingItems"]);
        });
    }

    [Fact]
    public async Task A_message_attempt_uses_the_channel_named_by_the_plan()
    {
        var db = NewDb();
        var insufficiency = Raise(channels: "email,email,call,call,call,sms,whatsapp");

        Assert.True(new FollowUpNotificationDispatcher(db).DispatchAttempt(insufficiency, 7, Monday));

        var command = Assert.Single(await SentAsync(db));

        Assert.Equal(FollowUpNotificationDispatcher.WhatsAppChannel, command.Channel);
        Assert.Equal("+966500000001", command.Recipient);
        Assert.Equal("insufficiency.attempt-7", command.TemplateKey);
        Assert.Equal("7", command.Data!["attemptNumber"]);
        Assert.Equal("WhatsApp", command.Data!["contactChannel"]);
    }

    [Fact]
    public async Task A_call_attempt_is_left_to_the_imt_agent()
    {
        var db = NewDb();
        var insufficiency = Raise();

        Assert.False(new FollowUpNotificationDispatcher(db).DispatchAttempt(insufficiency, 3, Monday));

        Assert.Empty(await db.OutboxMessages.ToArrayAsync());
    }

    [Fact]
    public async Task A_missing_address_is_not_treated_as_a_contact()
    {
        var db = NewDb();
        var dispatcher = new FollowUpNotificationDispatcher(db);

        var anonymous = Raise(FollowUpContact.None);

        Assert.Equal(0, dispatcher.DispatchRaised(anonymous, Monday));
        Assert.False(dispatcher.DispatchAttempt(anonymous, 1, Monday));
        Assert.Empty(await SentAsync(db));

        // Email only: the SMS step cannot be delivered and stays on the worklist.
        var emailOnly = Raise(new FollowUpContact("applicant@example.com", null));

        Assert.True(dispatcher.DispatchAttempt(emailOnly, 1, Monday));
        Assert.False(dispatcher.DispatchAttempt(emailOnly, 6, Monday));
        Assert.Single(await SentAsync(db));
    }


    [Fact]
    public async Task Rejected_corrections_quote_the_reason_to_the_applicant()
    {
        var db = NewDb();
        var insufficiency = Raise();

        Assert.Equal(
            2,
            new FollowUpNotificationDispatcher(db).DispatchCorrectionsRejected(
                insufficiency, "The bank statement is not signed", Monday));

        var sent = await SentAsync(db);

        Assert.Equal(2, sent.Length);
        Assert.All(sent, command =>
        {
            Assert.Equal(FollowUpNotificationDispatcher.CorrectionsRejectedTemplate, command.TemplateKey);
            Assert.Equal("The bank statement is not signed", command.Data!["reason"]);
        });
    }

    [Fact]
    public async Task An_expired_window_escalates_to_the_team_leader()
    {
        var db = NewDb();
        var dispatcher = new FollowUpNotificationDispatcher(db);
        var insufficiency = Raise();

        // No team leader configured: the event is still published, so nothing is queued here.
        Assert.False(dispatcher.DispatchWindowExpired(insufficiency, null, Monday));
        Assert.Empty(await db.OutboxMessages.ToArrayAsync());

        Assert.True(dispatcher.DispatchWindowExpired(insufficiency, "team.leader@example.com", Monday));

        var command = Assert.Single(await SentAsync(db));

        Assert.Equal(FollowUpNotificationDispatcher.WindowExpiredTemplate, command.TemplateKey);
        Assert.Equal(FollowUpNotificationDispatcher.EmailChannel, command.Channel);
        Assert.Equal("team.leader@example.com", command.Recipient);
        Assert.Equal("FY-260302-00001", command.Data!["referenceNumber"]);
    }
}
