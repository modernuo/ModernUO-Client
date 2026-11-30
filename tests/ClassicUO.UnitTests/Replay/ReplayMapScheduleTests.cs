#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed partial class ReplayMapScheduleTests
{
    private static ReplaySceneManifest Manifest(bool exact=false) => new(ReplayManifestTests.Header() with
    { Provenance=exact?ReplayProvenance.Exact:ReplayProvenance.Synthetic,
      CaptureMode=exact?ReplayCaptureMode.FullClient:ReplayCaptureMode.Synthetic },
      new string('a',64),new[]{new ReplayMapBlock(0,12,15),new ReplayMapBlock(0,13,15)});

    [Fact]
    public void FacetPublicationBeforeDynamicPlacement()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var worldScope=new ReplayOfflineHost(new World { WarmupDone=true });
        worldScope.Begin(Header());
        var world=worldScope.World;
        using var maps=new ReplayMapSchedule(Manifest(),world);
        maps.SetBoundary(1); world.MapIndex=0;
        Assert.Equal(2,maps.PublishedCount);
        Assert.NotNull(world.Map.PeekChunkAt(12,15));
        worldScope.Dispatch(Entry(),2);
        Assert.NotNull(world.Player.TileChunk);
    }

    [Fact]
    public void ExactPublicationPreservesOriginalInterleaving()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(true),host.World);
        maps.SetBoundary(1); host.World.MapIndex=0;
        Assert.Equal(0,maps.PublishedCount);
        Publish(maps,2,13,15);
        host.Dispatch(Entry(),3);
        Assert.Null(host.World.Player.TileChunk);
        Publish(maps,4,12,15);
        Assert.NotNull(host.World.Player.TileChunk);
        Assert.Equal(new[]{new ReplayMapBlock(0,13,15),new ReplayMapBlock(0,12,15)}, maps.PublishedBlocks.ToArray());
    }

    [Fact]
    public void OutOfFootprintReadInvalidatesScene()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(),host.World);
        maps.SetBoundary(1); host.World.MapIndex=0;
        Assert.Throws<InvalidDataException>(()=>host.World.Map.GetChunk2(10,10));
        Assert.True(maps.Invalid);
        Assert.Throws<InvalidDataException>(maps.RequireValid);
    }

    [Fact]
    public void RendererDemandCannotPublishUnrecordedBlock()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(true),host.World);
        maps.SetBoundary(1); host.World.MapIndex=0;
        Assert.Null(host.World.Map.GetChunkForDraw(12,15));
        Assert.Equal(0,maps.PublishedCount);
        Assert.Throws<InvalidDataException>(()=>host.World.Map.GetChunk2(12,15));
    }

    [Fact]
    public void NormalizedPublicationAuditDoesNotPlaceTheBlockTwice()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(),host.World);
        maps.SetBoundary(1); host.World.MapIndex=0;
        ulong before=ClassicUO.Game.Map.TileOrder.NextSeq;
        Publish(maps,2,12,15); Publish(maps,3,13,15);
        Assert.Equal(2,maps.PublishedCount);
        Assert.Equal(before,ClassicUO.Game.Map.TileOrder.NextSeq);
    }

    [Fact]
    public void UnsupportedPublicationInvalidatesScene()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(true),host.World);
        maps.SetBoundary(1); host.World.MapIndex=0;
        static void Apply(ReplayMapSchedule target)
        {
            Span<byte> bytes=stackalloc byte[64];
            int n=ReplayPayloads.Publication(bytes,1,1,0,12,15,0,ReplayPublicationKind.MapPatch,new byte[32]);
            var e=new ReplayEvent(ReplayEventKind.SemanticPublication,2,0,0,ReplayPhase.BeforeUpdate,bytes[..n]);
            target.Apply(e);
        }
        var error=Assert.Throws<InvalidDataException>(()=>Apply(maps));
        Assert.Contains("UNSUPPORTED_INPUT",error.Message);
        Assert.True(maps.Invalid);
    }

    private static ReplayHeader Header()
    {
        var row=new ReplayPacketDefinition(ReplayPacketDirection.Server,0x1B,new ClassicUO.Network.PacketsTable(PacketPipe.Version).GetPacketLength(0x1B));
        return ReplayClockTests.Header() with { WireVersion=new(7,0,13,0), PacketTable=new[]{row}, PacketTableSha256=ReplayHeader.ComputePacketTableSha256(new[]{row}) };
    }
    private static byte[] Entry()=>new PacketBuilder(0x1B,false).U32(1).U32(0).U16(0x190).U16(100).U16(120).U16(0).U8(3).Zero(19).Build();

    private static void Publish(ReplayMapSchedule maps,ulong sequence,uint x,uint y)
    {
        Span<byte> hash=stackalloc byte[32]; maps.WriteBlockHash(new(0,x,y),hash);
        Span<byte> payload=stackalloc byte[64];
        int n=ReplayPayloads.Publication(payload,1,1,0,x,y,0,ReplayPublicationKind.PublishBlock,hash);
        var e=new ReplayEvent(ReplayEventKind.SemanticPublication,sequence,0,0,ReplayPhase.BeforeUpdate,payload[..n]);
        maps.Apply(e);
    }
}
#endif
