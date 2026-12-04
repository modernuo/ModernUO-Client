using System.Reflection;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

[Collection("CachePool")]
public class FrameStatsAllocationTests
{
    [Fact]
    public void Top_Phases_Select_Distinct_Indices_With_Stable_Ties_Without_Allocating()
    {
        var phase = Enumerable.Range(0, (int)FramePhase.Count).Select(_ => new float[1]).ToArray();
        {
            foreach (var values in phase) values[0] = 0;
            phase[(int)FramePhase.SceneUpdate][0] = 500;
            phase[(int)FramePhase.Update][0] = 500;
            phase[(int)FramePhase.Draw][0] = 500;
            phase[(int)FramePhase.WorldPrepare][0] = 30;
            phase[(int)FramePhase.WalkLight][0] = 30;
            phase[(int)FramePhase.Lights][0] = 20;
            Span<int> top = stackalloc int[3];
            FrameStats.SelectTopPhases(phase, 0, top);
            Assert.Equal(new[] { (int)FramePhase.WorldPrepare, (int)FramePhase.WalkLight, (int)FramePhase.Lights }, top.ToArray());
            AllocationAssert.Zero(() =>
            {
                Span<int> selected = stackalloc int[3];
                FrameStats.SelectTopPhases(phase, 0, selected);
            }, operationsPerBatch: 100);
        }
    }

    [Fact]
    public void Slow_Frame_Flush_Returns_Total_Snapshot_From_Before_Formatting()
    {
        var flush = (Func<string, long>)typeof(FrameStats).GetMethod("FlushSlowFrames", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate(typeof(Func<string, long>));
        SlowFrameStats.Reset();
        flush("window");
        long before = GC.GetTotalAllocatedBytes(true);
        long snapshot = flush("window");
        long after = GC.GetTotalAllocatedBytes(true);
        Assert.InRange(snapshot - before, 0, 1024);
        Assert.True(after - snapshot >= 2048, "the slow-frame output builder belongs after the snapshot");
    }
}
