#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Pack;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayMapScheduleTests
{
    [Fact]
    public void PublicTerrainReadOutsideFootprintInvalidatesScene()
    {
        using var seam=new GameSeam(mapBlocks:32);
        using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
        using var maps=new ReplayMapSchedule(Manifest(),host.World); maps.SetBoundary(1); host.World.MapIndex=0;
        Assert.Throws<InvalidDataException>(()=>host.World.Map.GetTileZ(80,80));
        Assert.True(maps.Invalid);
    }

    [Fact]
    public void TexturedBorderUsesPrivatePackHaloWithoutPublishingNeighbors()
    {
        using var seam=new GameSeam(mapBlocks:32);
        var fm=seam.Game.UO.FileManager;
        string path=fm.Pack.PathOf("map/0/r_0_0.bin"); Directory.CreateDirectory(Path.GetDirectoryName(path));
        byte[] previous=File.Exists(path)?File.ReadAllBytes(path):null;
        var sprites=typeof(TexmapsLoader).GetField("_sprites",BindingFlags.Instance|BindingFlags.NonPublic);
        object oldSprites=sprites.GetValue(fm.Texmaps);
        try
        {
            var blocks=new BlockData[32*32];
            for(int y=14;y<=16;y++) for(int x=11;x<=13;x++)
            {
                var land=new LandCell[64];
                for(int i=0;i<64;i++) land[i].Z=(sbyte)(x==12&&y==15?2:9);
                blocks[y*32+x]=new BlockData(land,Array.Empty<StaticCell>());
            }
            RegionFile.Write(path,new RegionHeader { Facet=0,BlocksW=32,BlocksH=32 },blocks);
            sprites.SetValue(fm.Texmaps,new[]{new SpriteEntry { OrigW=64,OrigH=64 }});
            using var host=new ReplayOfflineHost(new World { WarmupDone=true }); host.Begin(Header());
            var manifest=new ReplaySceneManifest(ReplayManifestTests.Header(),new string('a',64),new[]{new ReplayMapBlock(0,12,15)});
            using var maps=new ReplayMapSchedule(manifest,host.World); maps.SetBoundary(1); host.World.MapIndex=0;
            var landAtEdge=Assert.IsType<Land>(host.World.Map.PeekChunkAt(12,15).Tiles[7,7]);
            Assert.True(landAtEdge.IsStretched);
            Assert.Equal(36,landAtEdge.YOffsets.Right);
            Assert.Equal(1,host.World.Map.GetUsedChunks().Count());
            Assert.Equal(64UL,TileOrder.NextSeq);
            Assert.False(maps.Invalid);
        }
        finally
        {
            sprites.SetValue(fm.Texmaps,oldSprites);
            if(previous==null) File.Delete(path); else File.WriteAllBytes(path,previous);
        }
    }
}
#endif
