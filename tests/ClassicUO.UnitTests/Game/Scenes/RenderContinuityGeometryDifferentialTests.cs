using System.Reflection;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderContinuityGeometryDifferentialTests
{
    // Hand-checked front intervals relative to mobile (20,20); no production scan helpers in the oracle.
    private static readonly (short X,short Y,int Lo,int Hi,int FaceLo,int FaceHi)[] Direct =
        [(1,0,28,44,22,44),(0,1,-44,-28,-44,-22),(1,1,-22,22,-22,22),
         (2,0,50,66,44,66),(0,2,-66,-50,-66,-44)];

    [Theory]
    [InlineData(false,false,false)] [InlineData(false,false,true)]
    [InlineData(false,true,false)] [InlineData(false,true,true)]
    [InlineData(true,false,false)] [InlineData(true,false,true)]
    [InlineData(true,true,false)] [InlineData(true,true,true)]
    public void EachTileKeepsOwnDirectCoveragePlusOnlyExplicitOffScanMembers(bool metadata,bool groups,bool reverse)
    {
        var oldSettings=Settings.GlobalSettings; var oldTiles=Chunk.StaticTileData;
        var oldSprites=MobileWallOrder.SpritesForTests; var oldResolver=StaticClipResolver.ResolverForTests;
        var output=new List<object>();
        try
        {
            Settings.GlobalSettings=new Settings { RenderMetadata=metadata,RenderGroupMetadata=groups };
            var tiles=new StaticTiles[65536];
            tiles[42].Flags=tiles[43].Flags=TileFlag.Wall; tiles[42].Height=tiles[43].Height=20;
            Chunk.StaticTileData=tiles;
            MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
            foreach(bool faces in new[]{false,true})
            foreach(bool high in new[]{false,true})
            foreach(bool applicable in new[]{false,true})
            foreach(var target in Direct)
            {
                var clips=new RenderMetadata(RenderMetadata.Empty,new RenderClips([
                    new(42,RenderContext.World,new() { Fields=ClipVisualFields.Faces,
                        Faces=new([new(new(256,0),new(256,256)),new(new(0,256),new(256,256))]) })]));
                StaticClipResolver.ResolverForTests=new RenderFactResolver(clips,metadata && faces);
                var world=new World(); var map=new ClassicUO.Game.Map.Map(world,0,8,8);
                map.LoadEmptyChunkForTest(2,2);
                var role=applicable?RenderGroupRole.Continuity:RenderGroupRole.Component;
                var members=new RenderGroupMember[] {
                    new(42,1,0,(short)(high?50:0),role,4),
                    new(42,target.X,target.Y,0,role,4),
                    new(42,3,3,0,role,4),
                    new(42,3,3,1,role,5) };
                var catalog=new RenderGroupCatalog([new RenderGroupTemplate(7,members)]);
                var occurrences=new Dictionary<(ushort,ushort,sbyte),uint>();
                var keys=members.Select(m=>
                {
                    var pos=((ushort)(20+m.X),(ushort)(20+m.Y),(sbyte)m.Z);
                    occurrences.TryGetValue(pos,out uint occurrence); occurrences[pos]=occurrence+1;
                    return new PlacementKey(0,pos.Item1,pos.Item2,pos.Item3,m.Graphic,occurrence);
                }).ToArray();
                const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                var rows=keys.Select((k,i)=>new RenderPlacementRecord(k,1,7,(ushort)i,hash)).ToArray();
                var sources=keys.Select((k,i)=>(k,i)).ToDictionary(p=>(p.k.Block,p.i),p=>p.k);
                var index=new RenderGroupIndex(catalog,new(0,catalog,rows),groups,_=>hash,sourceKeys:sources);
                typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(map,index);
                index.LoadBlock(keys[0].Block,hash);
                foreach(int i in reverse?Enumerable.Range(0,keys.Length).Reverse():Enumerable.Range(0,keys.Length))
                {
                    var k=keys[i]; var obj=new Static(world) { Graphic=k.OriginalGraphic,X=k.X,Y=k.Y,Z=k.Z };
                    index.BindSourceObject(obj,k.Block,i);
                    map.GetChunk(k.X,k.Y,false).AddGameObject(obj,k.X&7,k.Y&7);
                }
                // Neighbours on both a direct tile and the remote member tile must keep their own admission.
                var directOther=new Static(world) { Graphic=43,X=(ushort)(20+target.X),Y=(ushort)(20+target.Y),Z=2 };
                map.GetChunk(directOther.X,directOther.Y,false).AddGameObject(directOther,directOther.X&7,directOther.Y&7);
                map.GetChunk(23,23,false).AddGameObject(new Static(world) { Graphic=43,X=23,Y=23,Z=2 },7,7);
                var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,20,20,0,ref scan);
                var actual=scan.Walls.Take(scan.Count).Select(w=>new {w.X,w.Y,w.Z,w.Graphic,w.D,w.Lo,w.Hi,w.Floor}).ToArray();
                output.Add(new {metadata,groups,reverse,faces,high,applicable,target.X,target.Y,walls=actual});
                var expected=new HashSet<(int X,int Y,int Z,int Graphic,int D,int Column)>();
                void Expect(int x,int y,int z,int graphic,int lo,int hi)
                {
                    for(int col=lo;col<hi;col++) expected.Add((x,y,z,graphic,100*(x+y)+128+z,col));
                }
                bool authored=metadata && faces;
                bool continuous=metadata && groups && applicable;
                // Canonical authored post segments can add the other face along a contiguous X row.
                bool legacyRow=authored && !continuous && target.X==2 && target.Y==0;
                Expect(20+target.X,20+target.Y,0,42,legacyRow?22:authored?target.FaceLo:target.Lo,authored?target.FaceHi:target.Hi);
                Expect(20+target.X,20+target.Y,2,43,target.Lo,target.Hi);
                if(!high) Expect(21,20,0,42,legacyRow?0:authored?22:28,44);
                if(metadata && groups && applicable) Expect(23,23,0,42,-22,22);
                var columns=actual.SelectMany(w=>Enumerable.Range(w.Lo,w.Hi-w.Lo)
                    .Select(col=>((int)w.X,(int)w.Y,(int)w.Z,(int)w.Graphic,w.D,col))).ToHashSet();
                Assert.True(expected.SetEquals(columns),$"metadata={metadata} groups={groups} reverse={reverse} faces={faces} high={high} applicable={applicable} target={target.X},{target.Y}: missing={string.Join(';',expected.Except(columns))}; extra={string.Join(';',columns.Except(expected))}");
                Assert.All(actual,w=>Assert.False(w.Floor));
                if(metadata && groups && applicable && high && target.X==0 && target.Y==1 && !faces)
                    AllocationAssert.Zero(()=> { scan.Clear(); MobileWallOrder.ScanAt(map,20,20,0,ref scan); },operationsPerBatch:1000);
            }
        }
        finally
        {
            string path=Environment.GetEnvironmentVariable("VMETA_REVIEW_OUTPUT");
            if(!string.IsNullOrEmpty(path)) System.IO.File.WriteAllText(path+$"-geometry-{metadata}-{groups}-{reverse}.json",JsonSerializer.Serialize(output,new JsonSerializerOptions {WriteIndented=true}));
            Settings.GlobalSettings=oldSettings; Chunk.StaticTileData=oldTiles;
            MobileWallOrder.SpritesForTests=oldSprites; StaticClipResolver.ResolverForTests=oldResolver;
        }
    }
}
