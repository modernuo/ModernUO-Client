#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Threading;
using ClassicUO.Replay;
using ClassicUO.Utility;
using ClassicUO.Renderer.Animations;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.TestSupport;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayClockTests
{
    internal static ReplayHeader Header() => ReplayFormatTests.Header() with { Clocks = ReplayClock.Inventory() };

    [Theory]
    [InlineData(ReplayClockMode.Capture)]
    [InlineData(ReplayClockMode.Replay)]
    public void SemanticClocksLatchedWithinCallback(ReplayClockMode mode)
    {
        uint ticks = Time.Ticks, frame = Time.Frame; float delta = Time.Delta;
        using (var clock = new ReplayClock(Header(), mode))
        {
            clock.Latch(1234567);
            long atlas = AtlasPageClock.MonotonicMs();
            long gpu = Uo.Render.ReplayRenderClock.Timestamp;
            Thread.Sleep(15);
            Assert.Equal(1234u, Time.Ticks);
            Assert.Equal(1234L, atlas);
            Assert.Equal(atlas, AtlasPageClock.MonotonicMs());
            Assert.Equal(gpu, Uo.Render.ReplayRenderClock.Timestamp);
            Assert.Equal(1234567UL, clock.TimeUs);
        }
        Assert.Equal(ticks, Time.Ticks); Assert.Equal(frame, Time.Frame); Assert.Equal(delta, Time.Delta);
    }

    [Fact]
    public void DeltaAndDrawHistory()
    {
        using var clock = new ReplayClock(Header(), ReplayClockMode.Replay);
        clock.Schedule(ReplayEventKind.Update, new(10000,10000,1,0,10000,false));
        Assert.Equal(.01f, Time.Delta); Assert.Equal(1u, Time.Frame);
        clock.Schedule(ReplayEventKind.DrawBoundary, new(12000,12000,1,1,12000,false));
        clock.Schedule(ReplayEventKind.DrawBoundary, new(19000,10000,1,2,7000,true));
        clock.Schedule(ReplayEventKind.Update, new(47000,37000,2,2,37000,false));
        Assert.Equal(.037f, Time.Delta); Assert.Equal(2u, Time.Frame);
        Assert.Equal(2UL, clock.DrawCount); Assert.Equal(1UL, clock.SkippedDrawCount);
        Assert.Equal(19000UL, clock.LastDrawUs);
    }

    [Fact]
    public void ReplayOverTickWrap()
    {
        ulong origin = ((ulong)uint.MaxValue - 2) * 1000;
        using var clock = new ReplayClock(Header() with { InitialTimeUs=origin }, ReplayClockMode.Replay);
        clock.Schedule(ReplayEventKind.Update,new(origin+10000,10000,1,0,10000,false));
        Assert.Equal(7u,Time.Ticks); Assert.Equal(.01f,Time.Delta);
        Assert.Equal((long)(origin/1000+10), AtlasPageClock.MonotonicMs());
    }

    [Fact]
    public void LongGapNotClamped()
    {
        using var clock=new ReplayClock(Header(),ReplayClockMode.Replay);
        clock.Schedule(ReplayEventKind.Update,new(90000000,90000000,1,0,90000000,false));
        Assert.Equal(90f,Time.Delta); Assert.Equal(90000u,Time.Ticks);
    }

    [Fact]
    public void DrawOnlyUsesRecordedElapsedWithoutInventingAnUpdate()
    {
        using var clock=new ReplayClock(Header(),ReplayClockMode.Replay);
        // This is the exact schedule accepted by T1's DrawOnlyFramesAndFinalCheckpointCursorAreLegal.
        clock.Schedule(ReplayEventKind.DrawBoundary,new(1,1,0,1,0,false));
        Assert.Equal(0f,Time.Delta); Assert.Equal(0u,Time.Frame);
        Assert.Equal(0.0,Uo.Render.ReplayRenderClock.DrawElapsedSeconds);
        Assert.Equal(1UL,clock.DrawCount);
    }

    [Fact]
    public void UpdatePreservesDeltaWhenRecordedElapsedIsSmaller()
    {
        using var clock=new ReplayClock(Header(),ReplayClockMode.Replay);
        clock.Schedule(ReplayEventKind.Update,new(10000,10000,1,0,0,false));
        Assert.Equal(.01f,Time.Delta);
    }

    [Fact]
    public void UnregisteredSemanticClockRejected()
    {
        var header=Header(); header.Clocks[1]=header.Clocks[1] with { Name="unreviewed" };
        Assert.Throws<InvalidDataException>(()=>new ReplayClock(header,ReplayClockMode.Replay));
    }

    [Fact]
    public void ScheduleRejectsInventedDeltaOrMissingBoundary()
    {
        using var clock=new ReplayClock(Header(),ReplayClockMode.Replay);
        Assert.Throws<InvalidDataException>(()=>clock.Schedule(ReplayEventKind.Update,new(10000,1,1,0,10000,false)));
    }

    [Fact]
    public void ClockIsMutationThreadOwned()
    {
        using var clock=new ReplayClock(Header(),ReplayClockMode.Replay);
        Exception error=null;
        var worker=new Thread(()=> { try { clock.Latch(100); } catch(Exception ex){ error=ex; } });
        worker.Start(); worker.Join(); Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void RngStateCodecIsExactAndRejectsZero()
    {
        var previous=RandomHelper.Save();
        try
        {
            RandomHelper.Restore(new RandomHelper.State(1,2,3,4));
            Span<byte> bytes=stackalloc byte[32]; RandomHelper.ExportState(bytes);
            Assert.Equal(1,bytes[0]); Assert.Equal(2,bytes[8]); Assert.Equal(3,bytes[16]); Assert.Equal(4,bytes[24]);
            int expected=RandomHelper.GetValue(); RandomHelper.ImportState(bytes); Assert.Equal(expected,RandomHelper.GetValue());
            Assert.Throws<ArgumentException>(()=>RandomHelper.ImportState(new byte[32]));
        }
        finally { RandomHelper.Restore(previous); }
    }

    [Fact]
    public void BoundaryAndRngCodecAllocateNothingAfterWarmup()
    {
        using var clock=new ReplayClock(Header(),ReplayClockMode.Replay);
        var bytes=new byte[32]; RandomHelper.ExportState(bytes);
        AllocationAssert.Zero(()=> { clock.Latch(clock.TimeUs+1); RandomHelper.ImportState(bytes); RandomHelper.ExportState(bytes); });
    }
}
#endif
