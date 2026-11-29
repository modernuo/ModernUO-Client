#if CUO_DEVTOOLS
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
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
}
#endif
