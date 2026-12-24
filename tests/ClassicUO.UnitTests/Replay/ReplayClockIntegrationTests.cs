#if CUO_DEVTOOLS
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using ClassicUO.Host;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayClockIntegrationTests
{
    [Fact]
    public void EnvironmentNotReadFromCurrentDate()
    {
        using var seam=new GameSeam();
        var previous=JournalManager.SwapReplayEntries(new ClassicUO.Utility.Collections.Deque<JournalEntry>(16));
        try
        {
            using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Replay);
            clock.Latch(1234567);
            new JournalManager().Add("pinned",0,"",null,TextType.SYSTEM);
            Assert.Equal(DateTime.UnixEpoch.AddTicks(12345670),JournalManager.Entries[0].Time);
        }
        finally { JournalManager.SwapReplayEntries(previous); }
    }

    [Fact]
    public void IndependentLiveUpdateCannotOverwriteReplayBoundary()
    {
        using var seam=new GameSeam();
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Replay);
        clock.Latch(1234567);
        var update=typeof(GameController).GetMethod("Update",BindingFlags.NonPublic|BindingFlags.Instance);
        var exception=Assert.Throws<TargetInvocationException>(()=>update.Invoke(seam.Game,new object[]{new GameTime(TimeSpan.FromSeconds(999),TimeSpan.FromSeconds(100))}));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Contains("recorded",exception.InnerException.Message);
        Assert.Equal(1234u,Time.Ticks);
    }

    [Fact]
    public void GpuPolicyUsesLatchedTime()
    {
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Replay);
        clock.Latch(1234567);
        var store=(Uo.Render.ChunkStore)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.ChunkStore));
        store.ReuseMaintenance(1);
        long now=(long)typeof(Uo.Render.ChunkStore).GetField("_reuseTicks",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(store);
        Assert.Equal(Uo.Render.ReplayRenderClock.Timestamp,now);
    }

    [Fact]
    public void CaptureUpdateLatchesBeforeTheFirstClientCallback()
    {
        using var seam=new GameSeam();
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Capture);
        var update=typeof(GameController).GetMethod("Update",BindingFlags.NonPublic|BindingFlags.Instance);
        // The CPU seam has no window/graphics for the remainder of Update. Its entry must still latch first.
        try { update.Invoke(seam.Game,new object[]{new GameTime(TimeSpan.FromMilliseconds(10),TimeSpan.FromMilliseconds(7))}); }
        catch(TargetInvocationException) { }
        Assert.Equal(10000UL,clock.TimeUs); Assert.Equal(1UL,clock.UpdateCount);
        Assert.Equal(10u,Time.Ticks); Assert.Equal(.01f,Time.Delta); Assert.Equal(1u,Time.Frame);
    }

    [Fact]
    public void CaptureDrawLatchesBeforeTheFirstClientCallback()
    {
        using var seam=new GameSeam();
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Capture);
        var draw=typeof(GameController).GetMethod("Draw",BindingFlags.NonPublic|BindingFlags.Instance);
        try { draw.Invoke(seam.Game,new object[]{new GameTime(TimeSpan.FromMilliseconds(20),TimeSpan.FromMilliseconds(5))}); }
        catch(TargetInvocationException) { }
        Assert.Equal(20000UL,clock.TimeUs); Assert.Equal(1UL,clock.DrawCount);
        Assert.Equal(.005,Uo.Render.ReplayRenderClock.DrawElapsedSeconds);
        Assert.Equal(0u,Time.Frame); Assert.Equal(0f,Time.Delta);
    }

    [Fact]
    public void CaptureBoundaryHooksAllocateNothingAfterWarmup()
    {
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Capture);
        FrameTime time=default;
        AllocationAssert.Zero(()=>
        {
            ReplayClock.BeforeClientUpdate(time);
            ReplayClock.BeforeClientDraw(time);
        }, perCallSetup:()=>time=new FrameTime(
            TimeSpan.FromTicks(checked((long)(clock.TimeUs+16000)*10)),TimeSpan.FromMilliseconds(16)));
    }
}
#endif
