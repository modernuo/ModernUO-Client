#if CUO_DEVTOOLS
using System;
using System.IO;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayScheduleCheckTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothSwitchStatesCompareRecordedScheduleWithActualClockValues(bool scheduleEnabled)
    {
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        var checker = new ReplayScheduleCheck(0, true, scheduleEnabled);
        Observe(clock, checker, ReplayEventKind.Update, new(10000, 10000, 1, 0, 7000, false));
        Observe(clock, checker, ReplayEventKind.DrawBoundary, new(12000, 12000, 1, 1, 1000, true));
        Observe(clock, checker, ReplayEventKind.Update, new(47000, 37000, 2, 1, 9000, false));
        Assert.Equal(3UL, checker.Uses); Assert.Equal(0UL, checker.Mismatches);
        Assert.Equal(.037f, Time.Delta); Assert.Equal(2u, Time.Frame);
        Time.Ticks++;
        checker.Observe(new ReplayEvent(ReplayEventKind.OptionalDiagnostic, 5, 47000, 1, ReplayPhase.Draw, ReadOnlySpan<byte>.Empty));
        Assert.Equal(1UL, checker.Mismatches);
        Assert.Throws<InvalidDataException>(checker.RequireConsistent);
    }

    private static void Observe(ReplayClock clock, ReplayScheduleCheck checker, ReplayEventKind kind, ReplaySchedule schedule)
    {
        clock.Schedule(kind, schedule);
        Span<byte> bytes = stackalloc byte[48]; int n = ReplayPayloads.Schedule(bytes, schedule);
        checker.Observe(new ReplayEvent(kind, schedule.UpdateCount + schedule.DrawCount, schedule.TicksUs, 1,
            kind == ReplayEventKind.Update ? ReplayPhase.BeforeUpdate : ReplayPhase.Draw, bytes[..n]));
    }
}
#endif
