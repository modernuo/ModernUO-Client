#if CUO_DEVTOOLS
using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Game.Scenes;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.Host;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplaySkippedDrawClockTests
{
    private delegate double ElapsedOf(in FrameTime time);

    [Fact]
    public void FractionalSkippedDrawsUseTheRecordedElapsedAtTheActualCallSite()
    {
        using var module=ModuleDefinition.ReadModule(typeof(GameController).Assembly.Location);
        var update=module.GetType("ClassicUO.GameController").Methods.Single(m=>m.Name=="ClassicUO.Host.IHostedGame.Update");
        Assert.Contains(update.Body.Instructions,i=>i.Operand is MethodReference m &&
            m.DeclaringType.FullName=="ClassicUO.Replay.ReplayClock" && m.Name=="SkippedDrawElapsedMilliseconds");
        var method=typeof(ReplayClock).GetMethod("SkippedDrawElapsedMilliseconds",BindingFlags.Static|BindingFlags.NonPublic);
        Assert.NotNull(method);
        var elapsed=method.CreateDelegate<ElapsedOf>();
        var sample=new FrameTime(TimeSpan.FromTicks(166667),TimeSpan.FromTicks(166667));
        Assert.Equal(sample.Elapsed.TotalMilliseconds,elapsed(sample));
        using var clock=new ReplayClock(ReplayClockTests.Header(),ReplayClockMode.Capture);
        var source=new WorldSettleGate(); var replay=new WorldSettleGate(); var pass=new object();
        source.Begin(0,pass,0,0,0,false); source.End(false);
        replay.Begin(0,pass,0,0,0,false); replay.End(false);
        for(int i=1;i<=10000;i++)
        {
            sample=new FrameTime(TimeSpan.FromTicks(166667L*i),TimeSpan.FromTicks(166667));
            ReplayClock.BeforeClientDraw(sample,skipped:true);
            source.SkipTime(elapsed(sample));
            replay.SkipTime(clock.LastSchedule.ElapsedUs/1000.0);
        }
        double now=clock.TimeUs/1000.0+source.TimeoutMs-3;
        Assert.Equal(replay.Begin(now,pass,0,0,0,false),source.Begin(now,pass,0,0,0,false));
    }
}
#endif
