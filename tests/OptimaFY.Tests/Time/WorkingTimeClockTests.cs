using System.Globalization;
using OptimaFY.Core.Time;
using Xunit;

namespace OptimaFY.Tests.Time;

public sealed class WorkingTimeClockTests
{
    private static readonly WorkingDayCalendar Calendar = new(new WorkingDayOptions());

    private static DateTimeOffset At(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture);

    [Fact]
    public void Running_clock_counts_only_working_minutes()
    {
        var clock = WorkingTimeClock.Start(At("2026-01-04T08:00:00+03:00"));

        Assert.Equal(120d, clock.ElapsedMinutesAt(At("2026-01-04T10:00:00+03:00"), Calendar), 1);
    }

    [Fact]
    public void Pause_freezes_the_clock_and_resume_continues_without_reset()
    {
        var clock = WorkingTimeClock.Start(At("2026-01-04T08:00:00+03:00"));

        clock.Pause(At("2026-01-04T10:00:00+03:00"), Calendar);

        // While paused the elapsed value never grows, however much wall clock passes.
        Assert.Equal(120d, clock.ElapsedMinutesAt(At("2026-01-04T15:00:00+03:00"), Calendar), 1);
        Assert.False(clock.IsRunning);

        clock.Resume(At("2026-01-04T15:00:00+03:00"));

        Assert.Equal(180d, clock.ElapsedMinutesAt(At("2026-01-04T16:00:00+03:00"), Calendar), 1);
        Assert.Equal(0.375d, clock.ElapsedDaysAt(At("2026-01-04T16:00:00+03:00"), Calendar), 3);
    }

    [Fact]
    public void Rejected_correction_resumes_with_the_remaining_time()
    {
        var clock = WorkingTimeClock.Start(At("2026-01-04T08:00:00+03:00"));

        clock.Pause(At("2026-01-04T12:00:00+03:00"), Calendar);   // 4h consumed
        clock.Resume(At("2026-01-05T08:00:00+03:00"));            // next working day

        Assert.Equal(300d, clock.ElapsedMinutesAt(At("2026-01-05T09:00:00+03:00"), Calendar), 1);
    }

    [Fact]
    public void Restore_rebuilds_a_persisted_clock()
    {
        var restored = WorkingTimeClock.Restore(
            At("2026-01-04T08:00:00+03:00"),
            consumedMinutes: 240,
            runningSince: At("2026-01-05T08:00:00+03:00"));

        Assert.Equal(300d, restored.ElapsedMinutesAt(At("2026-01-05T09:00:00+03:00"), Calendar), 1);
    }

    [Fact]
    public void Pause_is_idempotent()
    {
        var clock = WorkingTimeClock.Start(At("2026-01-04T08:00:00+03:00"));

        clock.Pause(At("2026-01-04T09:00:00+03:00"), Calendar);
        clock.Pause(At("2026-01-04T11:00:00+03:00"), Calendar);

        Assert.Equal(60d, clock.ElapsedMinutesAt(At("2026-01-04T12:00:00+03:00"), Calendar), 1);
    }
}
