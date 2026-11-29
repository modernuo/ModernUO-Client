#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.IO;
using ClassicUO.Replay;
using ClassicUO.Renderer.Animations;
using ClassicUO.Utility;
using ClassicUO.UnitTests.Network;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayClockRangeTests
{
    private static ulong FirstInvalid()
    {
        ulong calendar=(ulong)((DateTime.MaxValue.Ticks-DateTime.UnixEpoch.Ticks)/10);
        ulong gpu=(ulong)(((UInt128)long.MaxValue*1000000)/(ulong)Stopwatch.Frequency);
        return Math.Min(calendar,gpu)+1;
    }

    [Fact]
    public void RejectedTimeLeavesAllDomainsAtThePreviousBoundary()
    {
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Replay);
        clock.Latch(1234567);
        var before=(clock.TimeUs,Time.Ticks,Time.Delta,Time.Frame,ReplayClockSource.TimeUs,
            AtlasPageClock.NowMs,Uo.Render.ReplayRenderClock.Timestamp,ReplayClockSource.CalendarNow);
        Assert.Throws<InvalidDataException>(()=>clock.Latch(FirstInvalid()));
        Assert.Equal(before,(clock.TimeUs,Time.Ticks,Time.Delta,Time.Frame,ReplayClockSource.TimeUs,
            AtlasPageClock.NowMs,Uo.Render.ReplayRenderClock.Timestamp,ReplayClockSource.CalendarNow));
    }

    [Fact]
    public void RejectedDrawLeavesRecordedElapsedUnchanged()
    {
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Replay);
        clock.Schedule(ReplayEventKind.DrawBoundary,new(10000,5000,0,1,5000,false));
        Assert.Throws<InvalidDataException>(()=>clock.Schedule(ReplayEventKind.DrawBoundary,new(FirstInvalid(),123456,0,2,123456,false)));
        clock.Latch(10001);
        Assert.Equal(.005,Uo.Render.ReplayRenderClock.DrawElapsedSeconds);
        Assert.Equal(1UL,clock.DrawCount);
    }
}
#endif
