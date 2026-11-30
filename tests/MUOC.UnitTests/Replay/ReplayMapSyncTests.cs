#if MUOC_DEVTOOLS
using MUOC.Game;
using MUOC.Game.Map;
using MUOC.Replay;
using MUOC.UnitTests.Network.Packets;
using Xunit;

namespace MUOC.UnitTests.Replay;

public sealed partial class ReplayMapScheduleTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public void ExactPublicationIgnoresLiveSyncPolicy(string sync) => ReplayCpuProbe.Run(typeof(ReplayMapScheduleTests),
        nameof(ProbeExactSync), ("MUOC_CHUNK_SYNC",sync));

    public static void ProbeExactSync() => new ReplayMapScheduleTests().ExactPublicationPreservesOriginalInterleaving();

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public void DecisionReadCannotDemandPublishUnderEitherSyncPolicy(string sync) => ReplayCpuProbe.Run(typeof(ReplayMapScheduleTests),
        nameof(ProbeDecisionSync), ("MUOC_CHUNK_SYNC",sync));

    public static void ProbeDecisionSync()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(true),host.World); maps.SetBoundary(1); host.World.MapIndex=0;
        ChunkReach reach=default;
        Assert.Null(host.World.Map.GetChunkForDecision(100,120,ref reach));
        Assert.Equal(1,reach.Missing); Assert.Equal(0,maps.PublishedCount); Assert.False(maps.Invalid);
    }
}
#endif
