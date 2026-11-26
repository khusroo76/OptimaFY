using OptimaFY.Core.Messaging;
using OptimaFY.InsuffEngine.Messaging;
using Xunit;

namespace OptimaFY.Tests.Messaging;

/// <summary>
/// The consumer only owns one decision: which message outcomes belong on a follow-up log. Getting it wrong
/// either burns an attempt on a retryable failure or lets another engine's mail settle a follow-up, so the
/// rule is pinned here without a broker.
/// </summary>
public sealed class NotificationEventsConsumerTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static EventEnvelope Envelope(
        string eventType,
        string templateKey,
        NotificationStatusMirror status = NotificationStatusMirror.Sent,
        Guid? caseId = null) =>
        EventEnvelopeFactory.Create(
            eventType,
            new NotificationOutcomeEvent(
                Guid.NewGuid(),
                caseId ?? Guid.NewGuid(),
                "applicant@example.com",
                templateKey,
                1,
                status,
                1,
                "provider-1",
                status == NotificationStatusMirror.Sent ? null : "mailbox full"),
            Now,
            EventContext.System,
            caseId ?? Guid.NewGuid());

    [Theory]
    [InlineData("insufficiency.attempt-1", 1)]
    [InlineData("insufficiency.attempt-7", 7)]
    [InlineData("INSUFFICIENCY.ATTEMPT-3", 3)]
    public void The_attempt_number_is_read_from_the_template_key(string templateKey, int expected)
    {
        Assert.True(NotificationEventsConsumer.TryAttemptNumber(templateKey, out var attemptNumber));
        Assert.Equal(expected, attemptNumber);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("insufficiency.attempt-")]
    [InlineData("insufficiency.attempt-0")]
    [InlineData("insufficiency.attempt-8")]
    [InlineData("insufficiency.attempt-one")]
    [InlineData("case.insufficiency-raised")]
    [InlineData("insuff.window-expired")]
    public void Any_other_message_is_not_a_follow_up(string? templateKey)
    {
        Assert.False(NotificationEventsConsumer.TryAttemptNumber(templateKey, out var attemptNumber));
        Assert.Equal(0, attemptNumber);
    }

    [Fact]
    public void A_delivered_follow_up_is_an_outcome_for_the_plan()
    {
        var envelope = Envelope(EventTypes.NotificationSent, "insufficiency.attempt-2");

        Assert.True(NotificationEventsConsumer.TryReadOutcome(envelope, out var outcome, out var attempt));

        Assert.Equal(2, attempt);
        Assert.Equal(NotificationStatusMirror.Sent, outcome.Status);
        Assert.Equal("provider-1", outcome.ProviderMessageId);
    }

    [Fact]
    public void An_abandoned_message_is_an_outcome_for_the_plan()
    {
        var envelope = Envelope(
            EventTypes.NotificationFailed, "insufficiency.attempt-4", NotificationStatusMirror.Abandoned);

        Assert.True(NotificationEventsConsumer.TryReadOutcome(envelope, out var outcome, out var attempt));

        Assert.Equal(4, attempt);
        Assert.Equal(NotificationStatusMirror.Abandoned, outcome.Status);
        Assert.Equal("mailbox full", outcome.Error);
    }

    [Fact]
    public void A_transient_failure_is_not_an_outcome()
    {
        // The communication module retries a failed message; recording it here would burn an attempt.
        var envelope = Envelope(
            EventTypes.NotificationFailed, "insufficiency.attempt-1", NotificationStatusMirror.Failed);

        Assert.False(NotificationEventsConsumer.TryReadOutcome(envelope, out _, out _));
    }

    [Fact]
    public void Another_engines_message_never_settles_a_follow_up()
    {
        Assert.False(NotificationEventsConsumer.TryReadOutcome(
            Envelope(EventTypes.NotificationSent, "case.acknowledgement"), out _, out _));

        // Even one of our templates is ignored when it carries no case to write to.
        Assert.False(NotificationEventsConsumer.TryReadOutcome(
            Envelope(EventTypes.NotificationSent, "insufficiency.attempt-1", caseId: Guid.Empty), out _, out _));

        Assert.False(NotificationEventsConsumer.TryReadOutcome(
            Envelope(EventTypes.InsufficiencyAttemptDue, "insufficiency.attempt-1"), out _, out _));
    }
}
