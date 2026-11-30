#if CUO_DEVTOOLS
using System;
using System.IO;
using ClassicUO.Game;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayMapScheduleTests
{
    [Fact]
    public void PublicationOutsideLoadedMapCannotClaimSuccess()
    {
        using var seam=new GameSeam(mapBlocks:16);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        var manifest=new ReplaySceneManifest(ReplayManifestTests.Header(),new string('a',64),new[]{new ReplayMapBlock(0,17,15)});
        using var maps=new ReplayMapSchedule(manifest,host.World); maps.SetBoundary(1);
        Assert.Throws<InvalidDataException>(()=>host.World.MapIndex=0);
        Assert.True(maps.Invalid); Assert.Equal(0,maps.PublishedCount);
    }

    [Fact]
    public void UnsignedPublicationCoordinateRejectsBeforeNarrowing()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(true),host.World); maps.SetBoundary(1); host.World.MapIndex=0;
        static void ApplyBad(ReplayMapSchedule target)
        {
            Span<byte> bytes=stackalloc byte[64]; Span<byte> hash=stackalloc byte[32]; hash.Clear();
            int n=ReplayPayloads.Publication(bytes,1,1,0,uint.MaxValue,15,0,ReplayPublicationKind.PublishBlock,hash);
            target.Apply(new ReplayEvent(ReplayEventKind.SemanticPublication,2,0,0,ReplayPhase.BeforeUpdate,bytes[..n]));
        }
        Assert.Throws<InvalidDataException>(()=>ApplyBad(maps));
        Assert.True(maps.Invalid); Assert.Throws<InvalidDataException>(maps.RequireValid);
    }
}
#endif
