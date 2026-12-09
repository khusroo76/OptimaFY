using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Application;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Messaging;
using OptimaFY.InsuffEngine.Persistence;
using OptimaFY.InsuffEngine.Storage;
using Xunit;

namespace OptimaFY.Tests.Insufficiencies;

/// <summary>
/// Exercises the engine end to end against the real EF model (in-memory provider): the customer
/// agreement is resolved and snapshotted, the sweep keeps the clock moving, the follow-up plan dispatches
/// through the communication module, and every transition leaves an outbox row behind.
/// </summary>
public sealed class InsufficiencyServiceTests
{
    private static readonly DateTimeOffset Monday = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The filesystem root a harness writes evidence to; deleted with the harness.</summary>
    private sealed class TestEnvironment : IHostEnvironment
    {
        public TestEnvironment(string root)
        {
            ContentRootPath = root;
        }

        public string EnvironmentName { get; set; } = "Test";

        public string ApplicationName { get; set; } = "OptimaFY.Tests";

        public string ContentRootPath { get; set; }

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed record Harness(
        InsuffDbContext Db,
        FixedSystemClock Clock,
        IWorkingDayCalendar Calendar,
        InsufficiencySlaProfileService Profiles,
        InsufficiencyService Service,
        FollowUpEvidenceStore Evidence,
        string EvidenceRoot);

    private static Harness Create(InsufficiencyOptions? options = null)
    {
        var db = new InsuffDbContext(
            new DbContextOptionsBuilder<InsuffDbContext>()
                .UseInMemoryDatabase($"insufficiencies-{Guid.NewGuid():N}")
                .Options);

        var clock = new FixedSystemClock(Monday);

        IWorkingDayCalendar calendar = new WorkingDayCalendar(new WorkingDayOptions
        {
            TimeZoneId = "UTC",
            WorkingDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"],
            StartTime = "08:00",
            EndTime = "16:00",
            Holidays = [],
        });

        var configured = Options.Create(options ?? new InsufficiencyOptions());
        var profiles = new InsufficiencySlaProfileService(db, clock, configured, NullTatAgreementSource.Instance);
        var root = Path.Combine(Path.GetTempPath(), "optimafy-tests", Guid.NewGuid().ToString("N"));
        var evidence = new FollowUpEvidenceStore(new TestEnvironment(root), configured);

        var service = new InsufficiencyService(
            db,
            clock,
            calendar,
            profiles,
            new FollowUpNotificationDispatcher(db),
            evidence,
            configured,
            NullLogger<InsufficiencyService>.Instance);

        return new Harness(db, clock, calendar, profiles, service, evidence, root);
    }

    private static InsufficiencySlaProfileInput Input(
        string name = "acme-retail",
        int window = 10,
        double green = 3,
        double amber = 5,
        double red = 7,
        int attempts = 4) =>
        new(
            name,
            window,
            green,
            amber,
            red,
            window,
            PauseWindowWhileReviewing: true,
            FollowUpChannels: string.Join(',', Enumerable.Repeat("call", attempts - 1).Prepend("email")),
            AttemptCount: attempts,
            AttemptDelays: Enumerable.Repeat(1, attempts).ToArray(),
            Unit: "working-days",
            WorkingWeek: "sunday,monday,tuesday,wednesday,thursday");

    private static Task<string[]> EventsAsync(InsuffDbContext db) =>
        db.OutboxMessages.Select(message => message.EventType).ToArrayAsync();

    private static Task<Insufficiency> ReloadAsync(InsuffDbContext db) =>
        db.Insufficiencies.Include(item => item.Attempts).SingleAsync();

    [Fact]
    public async Task Raising_uses_the_customer_agreement_and_freezes_it_for_that_case()
    {
        var harness = Create();

        await harness.Profiles.UpsertAsync("ACME", Input());

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00001", InsufficiencyType.MissingDocuments,
            "Bank statement missing", "ACME");

        Assert.True(raised.IsSuccess, raised.Error?.Message);

        var clock = raised.Value.Clock;

        Assert.Equal("acme", raised.Value.CustomerId);
        Assert.Equal("acme-retail", clock.SlaProfile);
        Assert.False(clock.UsesDefaultProfile);
        Assert.Equal(10, clock.ResponseWindowWorkingDays);
        Assert.Equal(10, clock.RemainingWorkingDays);
        Assert.Equal(harness.Calendar.AddWorkingDays(Monday, 10), clock.WindowEndsAt);
        Assert.Equal(SlaClockState.Running, clock.State);

        // A contract renegotiation must not move a deadline the applicant already knows about.
        await harness.Profiles.UpsertAsync("acme", Input(name: "acme-retail-v2", window: 5, green: 1, amber: 2, red: 3));

        var reread = await harness.Service.GetClockAsync(raised.Value.Id);

        Assert.True(reread.IsSuccess, reread.Error?.Message);
        Assert.Equal(10, reread.Value.ResponseWindowWorkingDays);
        Assert.Equal("acme-retail", reread.Value.SlaProfile);
    }

    [Fact]
    public async Task A_customer_without_a_profile_runs_on_the_house_default()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00002", InsufficiencyType.MissingData,
            "Employment gap", "globex");

        Assert.True(raised.IsSuccess, raised.Error?.Message);
        Assert.Equal("globex", raised.Value.CustomerId);
        Assert.Equal(21, raised.Value.Clock.ResponseWindowWorkingDays);
        Assert.Equal("default", raised.Value.Clock.SlaProfile);
        Assert.True(raised.Value.Clock.UsesDefaultProfile);
    }
    [Fact]
    public async Task The_sweep_moves_the_band_and_escalates_an_expired_window()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00003", InsufficiencyType.MissingDocuments,
            "Pay stub missing");

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 12);

        var amber = await harness.Service.SweepAsync();

        Assert.Equal(1, amber.Evaluated);
        Assert.Equal(1, amber.BandChanges);
        Assert.Equal(0, amber.Expired);

        var stored = await ReloadAsync(harness.Db);

        Assert.Equal(SlaBand.Amber, stored.Band);
        Assert.Equal(InsufficiencyStatusId.RaisedToApplicant, stored.Status);
        Assert.Contains(EventTypes.InsufficiencySlaBandChanged, await EventsAsync(harness.Db));

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 22);

        var expired = await harness.Service.SweepAsync();

        Assert.Equal(1, expired.Expired);
        Assert.Equal(1, expired.BandChanges);

        var escalated = await ReloadAsync(harness.Db);

        // BRD §6.5: the window elapsed, so the case leaves the IMT queue for the QA desk.
        Assert.Equal(InsufficiencyStatusId.HandedToQa, escalated.Status);
        Assert.Equal(SlaClockState.Closed, escalated.ClockState);
        Assert.Equal(SlaBand.Black, escalated.Band);
        Assert.False(escalated.IsOpen);

        var events = await EventsAsync(harness.Db);

        Assert.Contains(EventTypes.InsufficiencyWindowExpired, events);
        Assert.Contains(EventTypes.InsufficiencyHandedToQa, events);
        Assert.Equal(2, events.Count(type => type == EventTypes.InsufficiencySlaBandChanged));

        // Nothing is left to sweep once the clock is closed.
        var afterwards = await harness.Service.SweepAsync();

        Assert.Equal(0, afterwards.Evaluated);
    }

    [Fact]
    public async Task A_due_attempt_is_announced_once_and_rescheduled_after_it_is_recorded()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00004", InsufficiencyType.MissingDocuments, "Missing page");

        // BRD §6.3: attempt 1 lands on the next working day.
        Assert.Equal(1, raised.Value.Clock.NextAttemptNumber);
        Assert.Equal(AttemptChannel.Email, raised.Value.Clock.NextAttemptChannel);
        Assert.Equal(harness.Calendar.AddWorkingDays(Monday, 1), raised.Value.Clock.NextAttemptDueAt);

        Assert.Equal(0, (await harness.Service.SweepAsync()).AttemptsDue);

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 1);

        var first = await harness.Service.SweepAsync();

        Assert.Equal(1, first.AttemptsDue);

        var second = await harness.Service.SweepAsync();

        Assert.Equal(0, second.AttemptsDue);
        Assert.Single(await EventsAsync(harness.Db), type => type == EventTypes.InsufficiencyAttemptDue);

        var recorded = await harness.Service.RecordAttemptAsync(
            raised.Value.Id, 1, AttemptOutcome.EmailBounced, "agent.one", "mailbox full");

        Assert.True(recorded.IsSuccess, recorded.Error?.Message);
        Assert.Equal(2, recorded.Value.Clock.NextAttemptNumber);
        Assert.Equal(
            harness.Calendar.AddWorkingDays(harness.Clock.UtcNow, 3),
            recorded.Value.Clock.NextAttemptDueAt);
        Assert.Equal(6, recorded.Value.Clock.AttemptsRemaining);

        var events = await EventsAsync(harness.Db);

        Assert.Contains(EventTypes.InsufficiencyAttemptRecorded, events);
        Assert.Contains(EventTypes.InsufficiencyAttemptScheduled, events);
    }

    [Fact]
    public async Task Corrections_pause_the_clock_and_a_rejection_resumes_it()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00005", InsufficiencyType.MissingDocuments, "Missing page");

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 2);

        await harness.Service.RecordResponseIfOpenAsync(raised.Value.Id);

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 6);

        var paused = await harness.Service.GetClockAsync(raised.Value.Id);

        Assert.True(paused.IsSuccess, paused.Error?.Message);
        Assert.Equal(SlaClockState.Paused, paused.Value.State);
        Assert.Equal(2, paused.Value.ElapsedWorkingDays);

        await harness.Service.ResumeIfPausedAsync(raised.Value.Id);

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 7);

        var resumed = await harness.Service.GetClockAsync(raised.Value.Id);

        Assert.Equal(SlaClockState.Running, resumed.Value.State);
        Assert.Equal(3, resumed.Value.ElapsedWorkingDays);
        Assert.Equal(18, resumed.Value.RemainingWorkingDays);
    }
    [Fact]
    public async Task Agreements_are_validated_and_can_be_deactivated()
    {
        var harness = Create();

        var invalid = await harness.Profiles.UpsertAsync("acme", new InsufficiencySlaProfileInput(
            "acme-retail", 10, 9, 5, 7, 10));

        Assert.True(invalid.IsFailure);
        Assert.Equal(ErrorCodes.SlaProfileInvalid, invalid.Error?.Code);

        var tooLong = await harness.Profiles.UpsertAsync(
            "acme", new InsufficiencySlaProfileInput("acme-retail", 10, 3, 5, 7, 11));

        Assert.Equal(ErrorCodes.SlaProfileInvalid, tooLong.Error?.Code);

        // A seven-attempt plan needs fifteen days; a ten day window would strand attempts 5 to 7, so the
        // agreement is refused instead of silently dropping contacts the customer believes are promised.
        var stranded = await harness.Profiles.UpsertAsync(
            "acme", new InsufficiencySlaProfileInput("acme-retail", 10, 3, 5, 7, 10));

        Assert.Equal(ErrorCodes.SlaProfileInvalid, stranded.Error?.Code);
        Assert.Contains("follow-up plan", stranded.Error!.Message);

        // The same window with a plan that fits is accepted: the rule pushes the author to shorten the plan
        // instead of silently dropping the last contacts.
        var shorterPlan = await harness.Profiles.UpsertAsync(
            "acmeshort",
            new InsufficiencySlaProfileInput(
                "acme-retail", 10, 3, 5, 7, 10,
                AttemptCount: 4,
                AttemptDelays: [1, 2, 2, 2],
                FollowUpChannels: "email,call,call,sms"));

        Assert.True(shorterPlan.IsSuccess, shorterPlan.Error?.Message);
        Assert.Equal(4, shorterPlan.Value.AttemptCount);
        Assert.Equal(4, shorterPlan.Value.FollowUpPlan!.Count);

        await harness.Profiles.DeactivateAsync("acmeshort");

        var created = await harness.Profiles.UpsertAsync("ACMEX", Input());

        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.Equal("acmex", created.Value.CustomerId);
        Assert.True(created.Value.IsActive);

        var missing = await harness.Profiles.GetAsync("acme");

        Assert.Equal(ErrorCodes.SlaProfileNotFound, missing.Error?.Code);

        var deactivated = await harness.Profiles.DeactivateAsync("acmex");

        Assert.True(deactivated.IsSuccess, deactivated.Error?.Message);
        Assert.False(deactivated.Value.IsActive);
        Assert.Empty(await harness.Profiles.ListAsync());

        // A deactivated agreement no longer applies: new insufficiencies fall back to the default.
        var policy = await harness.Profiles.ResolveAsync("acmex");

        Assert.Equal("default", policy.Name);
        Assert.Equal(21, policy.ResponseWindowWorkingDays);
    }

    [Fact]
    public async Task Clocks_are_listed_most_urgent_first_and_filtered_by_customer()
    {
        var harness = Create();

        await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00006", InsufficiencyType.MissingDocuments, "Older", "acme");

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 5);

        await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00007", InsufficiencyType.MissingData, "Newer", "globex");

        var all = await harness.Service.ListClocksAsync();

        Assert.Equal(2, all.Count);
        // Most urgent first: the older insufficiency has used five days of its window.
        Assert.Equal("acme", all[0].CustomerId);
        Assert.Equal(16, all[0].RemainingWorkingDays);
        Assert.True(all[0].RemainingWorkingDays < all[1].RemainingWorkingDays);

        var acme = await harness.Service.ListClocksAsync("ACME");

        Assert.Single(acme);
        Assert.Equal("acme", acme[0].CustomerId);
        Assert.Equal(16, acme[0].RemainingWorkingDays);
    }

    [Fact]
    public async Task Raising_an_insufficiency_notifies_the_applicant_by_email_and_sms()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00010", InsufficiencyType.MissingDocuments, "Bank statement missing",
            null, new FollowUpContact("applicant@example.com", "+966500000001", "ar", "Noura"));

        Assert.True(raised.IsSuccess, raised.Error?.Message);

        var notifications = await NotificationsAsync(harness.Db);

        Assert.Equal(2, notifications.Length);
        Assert.All(notifications, command => Assert.Equal("case.insufficiency-raised", command.TemplateKey));

        var email = notifications.Single(command => command.Channel == FollowUpNotificationDispatcher.EmailChannel);
        var sms = notifications.Single(command => command.Channel == FollowUpNotificationDispatcher.SmsChannel);

        Assert.Equal("applicant@example.com", email.Recipient);
        Assert.Equal("+966500000001", sms.Recipient);
        Assert.Equal("ar", email.Locale);
        Assert.Equal("FY-260302-00010", email.Data!["referenceNumber"]);
        Assert.Equal("Bank statement missing", email.Data!["missingItems"]);
    }

    [Fact]
    public async Task A_due_follow_up_is_dispatched_to_the_communication_module_once()
    {
        var harness = Create();

        await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00011", InsufficiencyType.MissingDocuments, "Missing page",
            null, new FollowUpContact("applicant@example.com", "+966500000001"));

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 1);

        var sweep = await harness.Service.SweepAsync();

        Assert.Equal(1, sweep.AttemptsDue);
        Assert.Equal(1, sweep.NotificationsQueued);

        var followUps = (await NotificationsAsync(harness.Db))
            .Where(command => command.TemplateKey.StartsWith("insufficiency.attempt-", StringComparison.Ordinal))
            .ToArray();

        Assert.Single(followUps);
        Assert.Equal("insufficiency.attempt-1", followUps[0].TemplateKey);
        Assert.Equal(FollowUpNotificationDispatcher.EmailChannel, followUps[0].Channel);
        Assert.Equal("1", followUps[0].Data!["attemptNumber"]);

        // The attempt records that evidence was requested but stays scheduled until the provider answers.
        var stored = await ReloadAsync(harness.Db);
        var first = stored.Attempts.Single(attempt => attempt.AttemptNumber == 1);

        Assert.Null(first.Outcome);
        Assert.True(first.EvidenceRequested);
        Assert.Equal("insufficiency.attempt-1", first.TemplateKey);

        // A second pass does not send the same attempt twice.
        Assert.Equal(0, (await harness.Service.SweepAsync()).NotificationsQueued);
        Assert.Single(
            (await NotificationsAsync(harness.Db))
            .Where(command => command.TemplateKey == "insufficiency.attempt-1")
            .ToArray());
    }

    [Fact]
    public async Task A_provider_outcome_closes_the_attempt_and_schedules_the_next_one()
    {
        var harness = Create();
        var caseId = Guid.NewGuid();

        await harness.Service.RaiseAsync(
            caseId, "FY-260302-00012", InsufficiencyType.MissingDocuments, "Missing page",
            null, new FollowUpContact("applicant@example.com", "+966500000001"));

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 1);

        await harness.Service.SweepAsync();

        var notificationId = Guid.NewGuid();

        Assert.True(await harness.Service.RecordNotificationOutcomeAsync(
            caseId, 1, notificationId, delivered: true, "sim-123", null));

        var stored = await ReloadAsync(harness.Db);
        var attempt = stored.Attempts.Single(item => item.AttemptNumber == 1);

        Assert.Equal(AttemptStatus.Performed, attempt.Status);
        Assert.Equal(AttemptOutcome.Sent, attempt.Outcome);
        Assert.Equal(notificationId, attempt.NotificationId);
        Assert.Equal("sim-123", attempt.ProviderMessageId);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Equal(2, stored.NextAttemptNumber);
        Assert.Equal(harness.Calendar.AddWorkingDays(harness.Clock.UtcNow, 3), stored.NextAttemptDueAt);

        // A redelivered notification must not write the attempt twice.
        Assert.False(await harness.Service.RecordNotificationOutcomeAsync(
            caseId, 1, notificationId, delivered: true, "sim-123", null));
    }

    [Fact]
    public async Task A_telephone_follow_up_keeps_the_call_details_and_the_evidence_image()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00013", InsufficiencyType.MissingDocuments, "Missing page",
            null, new FollowUpContact("applicant@example.com", "+966500000001"));

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 1);

        // Attempts 1 and 2 are emails in the house plan; both were delivered.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var recorded = await harness.Service.RecordAttemptAsync(
                raised.Value.Id, attempt, AttemptOutcome.Sent, "notification-engine", null);

            Assert.True(recorded.IsSuccess, recorded.Error?.Message);

            harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(harness.Clock.UtcNow, 3);
        }

        var called = await harness.Service.RecordCallAsync(
            raised.Value.Id,
            attemptNumber: 3,
            outcome: AttemptOutcome.NoAnswer,
            performedBy: "imt.agent",
            calledNumber: "+966500000001",
            durationSeconds: 0,
            notes: "No answer after two rings",
            evidence: [Image()]);

        Assert.True(called.IsSuccess, called.Error?.Message);

        var attempt3 = called.Value.Attempts.Single(item => item.AttemptNumber == 3);

        Assert.Equal(AttemptStatus.Performed, attempt3.Status);
        Assert.Equal(AttemptOutcome.NoAnswer, attempt3.Outcome);
        Assert.Equal("+966500000001", attempt3.CalledNumber);
        Assert.Equal("imt.agent", attempt3.PerformedBy);
        Assert.Single(attempt3.Evidence!);
        Assert.Equal("image/png", attempt3.Evidence![0].ContentType);
        Assert.True(attempt3.Evidence![0].IsImage);

        var log = await harness.Service.GetFollowUpLogAsync(raised.Value.Id);

        Assert.True(log.IsSuccess, log.Error?.Message);
        Assert.Equal(3, log.Value.AttemptCount);
        Assert.Equal(1, log.Value.EvidenceCount);
        Assert.Equal(AttemptChannel.Call, log.Value.Plan[2]);

        var opened = await harness.Service.OpenEvidenceAsync(
            raised.Value.Id, 3, attempt3.Evidence![0].Id);

        Assert.True(opened.IsSuccess, opened.Error?.Message);

        var (evidence, stream) = opened.Value;

        await using (stream)
        {
            Assert.Equal(64, stream.Length);
            Assert.Equal("call.png", evidence.FileName);
        }

        Assert.True(Directory.Exists(harness.EvidenceRoot));
    }


    [Fact]
    public async Task Evidence_is_rejected_when_the_type_or_the_size_is_wrong()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00014", InsufficiencyType.MissingDocuments, "Missing page",
            null, new FollowUpContact("applicant@example.com", "+966500000001"));

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            await harness.Service.RecordAttemptAsync(
                raised.Value.Id, attempt, AttemptOutcome.Sent, "notification-engine", null);
        }

        var wrongType = await harness.Service.RecordCallAsync(
            raised.Value.Id, 3, AttemptOutcome.Answered, "imt.agent", "+966500000001", 30, null,
            [new EvidenceUpload("scan.exe", "application/octet-stream", 32, new MemoryStream(new byte[32]))]);

        Assert.True(wrongType.IsFailure);
        Assert.Equal(ErrorCodes.DocumentTypeNotAllowed, wrongType.Error?.Code);

        var tooBig = await harness.Service.RecordCallAsync(
            raised.Value.Id, 3, AttemptOutcome.Answered, "imt.agent", "+966500000001", 30, null,
            [new EvidenceUpload("call.png", "image/png", 11 * 1024 * 1024, new MemoryStream(new byte[8]))]);

        Assert.True(tooBig.IsFailure);
        Assert.Equal(ErrorCodes.DocumentTooLarge, tooBig.Error?.Code);

        var noImage = await harness.Service.RecordCallAsync(
            raised.Value.Id, 3, AttemptOutcome.Answered, "imt.agent", "+966500000001", 30, null,
            [new EvidenceUpload("signed.pdf", "application/pdf", 32, new MemoryStream(new byte[32]))]);

        Assert.True(noImage.IsFailure);
        Assert.Equal(ErrorCodes.DocumentTypeNotAllowed, noImage.Error?.Code);

        var missingEvidence = await harness.Service.RecordCallAsync(
            raised.Value.Id, 3, AttemptOutcome.Answered, "imt.agent", "+966500000001", 30, null, []);

        Assert.True(missingEvidence.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, missingEvidence.Error?.Code);
    }

    [Fact]
    public async Task An_expired_window_hands_the_case_to_qa_and_tells_the_team_leader()
    {
        var harness = Create(new InsufficiencyOptions { EscalationRecipient = "team.leader@example.com" });

        await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00015", InsufficiencyType.MissingDocuments, "Missing page",
            null, new FollowUpContact("applicant@example.com", "+966500000001"));

        harness.Clock.UtcNow = harness.Calendar.AddWorkingDays(Monday, 22);

        var sweep = await harness.Service.SweepAsync();

        Assert.Equal(1, sweep.Expired);
        Assert.Equal(1, sweep.ExpiredToQa);

        var stored = await ReloadAsync(harness.Db);

        Assert.Equal(InsufficiencyStatusId.HandedToQa, stored.Status);
        Assert.False(stored.IsOpen);
        Assert.All(
            stored.Attempts.Where(attempt => attempt.Status != AttemptStatus.Performed).ToArray(),
            attempt => Assert.Equal(AttemptStatus.Cancelled, attempt.Status));

        var escalation = (await NotificationsAsync(harness.Db))
            .Single(command => command.TemplateKey == FollowUpNotificationDispatcher.WindowExpiredTemplate);

        Assert.Equal("team.leader@example.com", escalation.Recipient);
        Assert.Equal("FY-260302-00015", escalation.Data!["referenceNumber"]);
    }

    [Fact]
    public async Task The_customer_agreement_can_replace_sms_with_whatsapp_in_the_plan()
    {
        var harness = Create();

        await harness.Profiles.UpsertAsync("acme", new InsufficiencySlaProfileInput(
            "acme-retail", 21, 9, 13, 17, 21, true, "email,email,call,call,call,sms,sms"));

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00016", InsufficiencyType.MissingDocuments, "Missing page", "acme");

        Assert.True(raised.IsSuccess, raised.Error?.Message);
        Assert.Equal(AttemptChannel.Sms, raised.Value.FollowUpPlan![6]);
        Assert.Equal(AttemptChannel.Email, raised.Value.FollowUpPlan![0]);

        // The plan is snapshotted: a later profile edit does not reshuffle a running case.
        await harness.Profiles.UpsertAsync("acme", new InsufficiencySlaProfileInput(
            "acme-retail", 21, 9, 13, 17, 21, true, "email,call,call,call,call,sms,whatsapp"));

        var reread = await harness.Service.GetFollowUpLogAsync(raised.Value.Id);

        Assert.True(reread.IsSuccess, reread.Error?.Message);
        Assert.Equal(AttemptChannel.Sms, reread.Value.Plan[6]);
    }

    [Fact]
    public async Task An_invalid_follow_up_plan_is_rejected_by_the_agreement()
    {
        var harness = Create();

        var invalid = await harness.Profiles.UpsertAsync("acme", new InsufficiencySlaProfileInput(
            "acme-retail", 21, 9, 13, 17, 21, true, "email,sms"));

        Assert.True(invalid.IsFailure);
        Assert.Equal(ErrorCodes.SlaProfileInvalid, invalid.Error?.Code);
    }

    [Fact]
    public async Task Assignment_and_marking_stay_out_of_the_lifecycle_and_land_in_the_trail()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00017", InsufficiencyType.MissingDocuments, "Missing page",
            null, new FollowUpContact("applicant@example.com", "+966500000001"));

        var id = raised.Value.Id;

        var assigned = await harness.Service.AssignAsync(
            id, "imt.agent.one", "taken from the queue", "supervisor");

        Assert.True(assigned.IsSuccess, assigned.Error?.Message);
        Assert.Equal("imt.agent.one", assigned.Value.AssignedTo);
        Assert.Equal("supervisor", assigned.Value.AssignedBy);
        Assert.NotNull(assigned.Value.AssignedAt);

        // Triage never moves the applicant-facing status.
        Assert.Equal(InsufficiencyStatusId.RaisedToApplicant, assigned.Value.Status);

        var again = await harness.Service.AssignAsync(id, "imt.agent.one", null, "supervisor");

        Assert.True(again.IsFailure);
        Assert.Equal(ErrorCodes.OwnerUnchanged, again.Error?.Code);

        var marked = await harness.Service.SetMarkAsync(
            id, InsufficiencyMark.Flagged, "the phone number is wrong", "imt.agent.one");

        Assert.True(marked.IsSuccess, marked.Error?.Message);
        Assert.Equal(InsufficiencyMark.Flagged, marked.Value.Mark);
        Assert.Equal("the phone number is wrong", marked.Value.MarkNote);
        Assert.Equal("imt.agent.one", marked.Value.MarkedBy);
        Assert.Equal(InsufficiencyStatusId.RaisedToApplicant, marked.Value.Status);

        // "None" is not a mark: clearing has its own operation.
        var none = await harness.Service.SetMarkAsync(id, InsufficiencyMark.None, null, "imt.agent.one");

        Assert.True(none.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, none.Error?.Code);

        var trail = await harness.Service.GetAuditTrailAsync(id, new InsufficiencyAuditQuery());

        Assert.True(trail.IsSuccess, trail.Error?.Message);

        var entries = trail.Value.Entries;

        Assert.Contains(entries, entry => entry.Action == InsufficiencyAuditActions.Raised);
        Assert.Contains(entries, entry => entry.Action == InsufficiencyAuditActions.Assigned);

        var marking = entries.Single(entry => entry.Action == InsufficiencyAuditActions.Marked);

        Assert.Equal("imt.agent.one", marking.Actor);
        Assert.Contains("the phone number is wrong", marking.Note);
        // Triage lines carry no status transition, so the reviewer sees a pure note against the item.
        Assert.Null(marking.FromStatus);
        Assert.Null(marking.ToStatus);

        var cleared = await harness.Service.ClearMarkAsync(id, "imt.agent.one");

        Assert.True(cleared.IsSuccess, cleared.Error?.Message);
        Assert.Equal(InsufficiencyMark.None, cleared.Value.Mark);
        Assert.Null(cleared.Value.MarkNote);
        Assert.Null(cleared.Value.MarkedAt);

        var unassigned = await harness.Service.ClearAssignmentAsync(id, "back to the queue", "supervisor");

        Assert.True(unassigned.IsSuccess, unassigned.Error?.Message);
        Assert.Null(unassigned.Value.AssignedTo);
        Assert.Null(unassigned.Value.AssignedBy);

        var twice = await harness.Service.ClearAssignmentAsync(id, null, "supervisor");

        Assert.True(twice.IsFailure);
        Assert.Equal(ErrorCodes.Conflict, twice.Error?.Code);

        var final = await harness.Service.GetAuditTrailAsync(id, new InsufficiencyAuditQuery { All = true });

        Assert.False(final.Value.HasMore);
        Assert.False(final.Value.Truncated);
        Assert.True(final.Value.Unpaged);
        Assert.Contains(final.Value.Entries, entry => entry.Action == InsufficiencyAuditActions.MarkCleared);
        Assert.Contains(final.Value.Entries, entry => entry.Action == InsufficiencyAuditActions.AssignmentCleared);
    }

    [Fact]
    public async Task The_worklist_filters_pages_and_counts_every_chip()
    {
        var harness = Create();

        var first = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00018", InsufficiencyType.MissingDocuments, "Bank statement", "acme");
        var second = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00019", InsufficiencyType.MissingData, "Employment gap", "globex");

        await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00020", InsufficiencyType.MissingDocuments, "Pay stub", "acme");

        await harness.Service.AssignAsync(first.Value.Id, "imt.agent.one", null, "supervisor");
        await harness.Service.SetMarkAsync(second.Value.Id, InsufficiencyMark.Acknowledged, null, "imt.agent.two");

        var page = await harness.Service.ListAsync(new InsufficiencyListQuery
        {
            Statuses = [InsufficiencyStatusId.RaisedToApplicant],
            Page = 1,
            PageSize = 2,
        });

        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(2, page.TotalPages);
        Assert.True(page.HasMore);
        Assert.False(page.Truncated);
        Assert.False(page.Unpaged);

        // The chips describe the whole filtered set, not the page that was returned.
        Assert.Equal(3, page.Totals.Total);
        Assert.Equal(3, page.Totals.Open);
        Assert.Equal(2, page.Totals.Unassigned);
        Assert.Equal(1, page.Totals.Marked);
        Assert.Equal(Enum.GetValues<SlaBand>().Length, page.Totals.ByBand.Count);
        Assert.Equal(Enum.GetValues<InsufficiencyStatusId>().Length, page.Totals.ByStatus.Count);
        Assert.Equal(3, page.Totals.ByStatus[nameof(InsufficiencyStatusId.RaisedToApplicant)]);
        Assert.Equal(0, page.Totals.ByStatus[nameof(InsufficiencyStatusId.Resolved)]);

        var next = await harness.Service.ListAsync(new InsufficiencyListQuery
        {
            Statuses = [InsufficiencyStatusId.RaisedToApplicant],
            Page = 2,
            PageSize = 2,
        });

        Assert.Single(next.Items);
        Assert.False(next.HasMore);

        // Owner and mark are first-class filters.
        var mine = await harness.Service.ListAsync(
            new InsufficiencyListQuery { AssignedTo = "imt.agent.one" });

        Assert.Equal("FY-260302-00018", Assert.Single(mine.Items).ReferenceNumber);

        var acknowledged = await harness.Service.ListAsync(
            new InsufficiencyListQuery { Marks = [InsufficiencyMark.Acknowledged] });

        Assert.Equal("FY-260302-00019", Assert.Single(acknowledged.Items).ReferenceNumber);

        var queue = await harness.Service.ListAsync(new InsufficiencyListQuery { Unassigned = true });

        Assert.Equal(2, queue.TotalCount);

        // Urgency order: the derived remaining working days, ascending.
        var urgent = await harness.Service.ListAsync(new InsufficiencyListQuery
        {
            Sort = InsufficiencySortField.RemainingDays,
            Descending = false,
            All = true,
        });

        Assert.Equal(3, urgent.Items.Count);
        Assert.True(urgent.Unpaged);
        Assert.Equal(3, urgent.PageSize);
        Assert.Equal(3, urgent.Totals.Total);
    }

    [Fact]
    public async Task A_worklist_larger_than_the_cap_is_reported_as_truncated()
    {
        var harness = Create(new InsufficiencyOptions { MaxWorklistRows = 2 });

        for (var index = 1; index <= 3; index++)
        {
            await harness.Service.RaiseAsync(
                Guid.NewGuid(), $"FY-260302-0003{index}", InsufficiencyType.MissingDocuments, "Missing page");
        }

        var list = await harness.Service.ListAsync(new InsufficiencyListQuery());

        Assert.True(list.Truncated);
        Assert.Equal(2, list.TotalCount);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(2, list.Totals.Total);
    }

    [Fact]
    public async Task The_audit_trail_pages_oldest_first_and_rejects_unknown_filters()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00021", InsufficiencyType.MissingDocuments, "Missing page");

        var id = raised.Value.Id;

        harness.Clock.UtcNow = Monday.AddHours(1);
        await harness.Service.AssignAsync(id, "imt.agent.one", null, "supervisor");

        harness.Clock.UtcNow = Monday.AddHours(2);
        await harness.Service.SetMarkAsync(
            id, InsufficiencyMark.UnderReview, "chasing evidence", "imt.agent.two");

        var (_, errors) = InsufficiencyAuditRequest.Bind(["nonsense"], null, null, 1, null, null);

        Assert.Contains("action", errors.Keys);

        var (_, reversed) = InsufficiencyAuditRequest.Bind(
            null, Monday.AddHours(2), Monday, null, null, null);

        Assert.Contains("from", reversed.Keys);

        // Repeated keys and comma lists both work, and casing is forgiven.
        var (unpaged, clean) = InsufficiencyAuditRequest.Bind(
            ["Marked,Assigned"], null, null, null, 0, null);

        Assert.Empty(clean);
        Assert.Equal(2, unpaged.Actions!.Count);

        var head = await harness.Service.GetAuditTrailAsync(
            id, new InsufficiencyAuditQuery { Page = 1, PageSize = 2 });

        Assert.True(head.IsSuccess, head.Error?.Message);
        Assert.Equal(2, head.Value.Entries.Count);
        Assert.True(head.Value.HasMore);
        Assert.True(head.Value.Truncated);
        Assert.True(head.Value.TotalCount > 2);
        Assert.Equal((int)Math.Ceiling(head.Value.TotalCount / 2.0), head.Value.TotalPages);

        var occurred = head.Value.Entries.Select(entry => entry.OccurredAt).ToArray();

        Assert.Equal(occurred.OrderBy(at => at).ToArray(), occurred);

        var onlyMarked = await harness.Service.GetAuditTrailAsync(
            id, new InsufficiencyAuditQuery { Actions = [InsufficiencyAuditActions.Marked] });

        Assert.True(onlyMarked.IsSuccess, onlyMarked.Error?.Message);
        Assert.All(onlyMarked.Value.Entries, entry => Assert.Equal(InsufficiencyAuditActions.Marked, entry.Action));

        var missing = await harness.Service.GetAuditTrailAsync(Guid.NewGuid(), new InsufficiencyAuditQuery());

        Assert.Equal(ErrorCodes.InsufficiencyNotFound, missing.Error?.Code);
    }

    [Fact]
    public async Task The_detail_payload_carries_the_next_action_and_the_head_of_the_trail()
    {
        var harness = Create();

        var raised = await harness.Service.RaiseAsync(
            Guid.NewGuid(), "FY-260302-00022", InsufficiencyType.MissingDocuments, "Missing page");

        var id = raised.Value.Id;

        await harness.Service.AssignAsync(id, "imt.agent.one", null, "supervisor");
        await harness.Service.SetMarkAsync(id, InsufficiencyMark.Acknowledged, "seen", "imt.agent.one");

        var detail = await harness.Service.GetDetailAsync(id, auditPageSize: 2);

        Assert.True(detail.IsSuccess, detail.Error?.Message);
        Assert.Equal(id, detail.Value.Insufficiency.Id);
        Assert.Equal("imt.agent.one", detail.Value.Insufficiency.AssignedTo);
        Assert.Equal(InsufficiencyMark.Acknowledged, detail.Value.Insufficiency.Mark);

        // Attempt 1 is planned for tomorrow, so the desk is only waiting on the applicant.
        Assert.Equal(InsufficiencyNextActions.AwaitResponse, detail.Value.NextAction);
        Assert.Equal(id, detail.Value.Audit.InsufficiencyId);
        Assert.Equal(2, detail.Value.Audit.Entries.Count);
        Assert.True(detail.Value.Audit.HasMore);

        var unknown = await harness.Service.GetDetailAsync(Guid.NewGuid());

        Assert.Equal(ErrorCodes.InsufficiencyNotFound, unknown.Error?.Code);
    }

    /// <summary>Every notification command the engine has queued, in order.</summary>
    private static async Task<NotificationRequestCommand[]> NotificationsAsync(InsuffDbContext db)
    {
        var rows = await db.OutboxMessages
            .Where(message => message.EventType == EventTypes.NotificationRequested)
            .ToArrayAsync();

        return rows
            .Select(row => EventSerializer.Deserialize(row.Payload)?.PayloadAs<NotificationRequestCommand>())
            .Where(command => command is not null)
            .Select(command => command!)
            .ToArray();
    }

    /// <summary>A small PNG stand-in; the engine validates the declared type and size.</summary>
    private static EvidenceUpload Image(
        string name = "call.png",
        string contentType = "image/png",
        int length = 64) =>
        new(name, contentType, length, new MemoryStream(new byte[length]));


}
