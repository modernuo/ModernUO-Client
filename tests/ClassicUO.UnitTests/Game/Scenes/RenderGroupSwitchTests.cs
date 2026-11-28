using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ReviewMap = ClassicUO.Game.Map.Map;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderGroupSwitchTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name,Private)!.SetValue(obj,value);
    static GameScene Scene(World world)
    {
        var scene=(GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        Set(scene,"_world",world); Set(scene,"_maxZ",50); Set(scene,"_alphaChanged",true);
        typeof(GameScene).GetProperty("FoliageIndex")!.SetValue(scene,(sbyte)7);
        return scene;
    }
    static (World,ReviewMap,RenderGroupIndex,Static[]) Fixture(bool groups, RenderGroupRole role, bool furniture)
    {
        var world=new World(); var map=new ReviewMap(world,0,8,8);
        typeof(World).GetProperty("Map")!.SetValue(world,map);
        for(int x=1;x<=4;x++) for(int y=1;y<=4;y++) map.LoadEmptyChunkForTest(x,y);
        var catalog=new RenderGroupCatalog([new RenderGroupTemplate(7,[new(42,1,1,0,role,4),new(42,3,1,0,role,4)])]);
        var keys=new PlacementKey[] {new(0,21,21,0,42,0),new(0,23,21,0,42,0)};
        var rows=keys.Select((k,i)=>new RenderPlacementRecord(k,1,7,(ushort)i,Hash)).ToArray();
        var sources=keys.Select((k,i)=>(k,i)).ToDictionary(p=>(p.k.Block,p.i),p=>p.k);
        var index=new RenderGroupIndex(catalog,new(0,catalog,rows),groups,_=>Hash,sourceKeys:sources);
        typeof(ReviewMap).GetProperty("RenderGroups",Private)!.SetValue(map,index);
        var objects=keys.Select(k=>new Static(world){Graphic=k.OriginalGraphic,X=k.X,Y=k.Y,Z=k.Z}).ToArray();
        for(int i=0;i<keys.Length;i++)
        {
            index.LoadBlock(keys[i].Block,Hash); index.BindSourceObject(objects[i],keys[i].Block,i);
            map.GetChunk(keys[i].X,keys[i].Y,false).AddGameObject(objects[i],keys[i].X&7,keys[i].Y&7);
        }
        var other=new Static(world){Graphic=43,X=22,Y=21,Z=0};
        map.GetChunk(22,21,false).AddGameObject(other,6,5);
        return (world,map,index,objects);
    }

    [Fact]
    public void AllSwitchCombinationsPreserveFallbackAndAdmitOnlyEnabledGroupFacts()
    {
        var oldSettings=Settings.GlobalSettings; var oldTiles=Chunk.StaticTileData;
        var oldSprites=MobileWallOrder.SpritesForTests;
        using var seam=new ClassicUO.UnitTests.Network.Packets.GameSeam();
        var array=typeof(GameScene).GetField("_foliages",BindingFlags.Static|BindingFlags.NonPublic)!;
        var oldArray=array.GetValue(null);
        try
        {
            array.SetValue(null,new GameObject[100]);
            var rows=new List<object>();
            var fallback=new Dictionary<(RenderGroupRole,bool),string>();
            foreach(bool metadata in new[]{false,true})
            foreach(bool groups in new[]{false,true})
            foreach(var role in new[]{RenderGroupRole.Component,RenderGroupRole.Continuity,RenderGroupRole.Foliage})
            foreach(bool furniture in new[]{false,true})
            {
                Settings.GlobalSettings=new Settings {RenderMetadata=metadata,RenderGroupMetadata=groups};
                var tiles=new StaticTiles[65536];
                tiles[42].Flags=tiles[43].Flags=furniture?0:TileFlag.Wall;
                tiles[42].Height=tiles[43].Height=20; Chunk.StaticTileData=tiles;
                MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
                var (world,map,index,objects)=Fixture(groups,role,furniture);
                var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,20,20,0,ref scan);
                var walls=scan.Walls.Take(scan.Count).Select(w=>new {w.X,w.Y,w.Z,w.Graphic,w.D,w.Lo,w.Hi,w.Floor}).ToArray();
                var scene=Scene(world); var obj=objects[0]; obj.FoliageIndex=7; obj.AlphaHue=100;
                typeof(GameScene).GetMethod("CheckIfBehindATree",Private)!.Invoke(scene,[obj,new StaticTiles()]);
                typeof(GameScene).GetMethod("ProcessAlpha",Private)!.Invoke(scene,[obj,new StaticTiles(),false]);
                int foliageCount=(int)typeof(GameScene).GetField("_foliageCount",Private)!.GetValue(scene)!;
                bool needsView=false;
                var relation=typeof(GameScene).Assembly.GetType("ClassicUO.Game.Scenes.RenderGroupRelations");
                if(relation!=null) needsView=(bool)relation.GetMethod("NeedsIndividualView",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[obj])!;
                var actual=JsonSerializer.Serialize(new {walls,foliageCount,alpha=obj.AlphaHue,needsView});
                if (!metadata && !groups) fallback[(role,furniture)]=actual;
                if (!(metadata && groups) || role==RenderGroupRole.Component)
                    Assert.Equal(fallback[(role,furniture)],actual);
                if (metadata && groups && role==RenderGroupRole.Foliage)
                {
                    Assert.Equal(1,foliageCount);
                    Assert.Equal(100,obj.AlphaHue);
                    Assert.True(needsView);
                }
                if (metadata && groups && role==RenderGroupRole.Continuity)
                {
                    Assert.Contains(walls,w=>w.X==23 && w.Y==21);
                    Assert.DoesNotContain(walls,w=>w.X==22 && w.Y==21);
                }
                rows.Add(new {metadata,groups,role=role.ToString(),furniture,walls,foliageCount,alpha=obj.AlphaHue,needsView});
            }
            var unions=new List<object>();
            foreach(bool metadata in new[]{false,true})
            foreach(bool groups in new[]{false,true})
            foreach(var range in new[]{(0xd45,0xd4c),(0xd5c,0xd62),(0xd73,0xd79),(0xd87,0xd8b),(0x12be,0x12c7),(0xd4d,0xd53),(0xd63,0xd69),(0xd7a,0xd7f),(0xd8c,0xd90)})
            {
                Settings.GlobalSettings=new Settings {RenderMetadata=metadata,RenderGroupMetadata=groups};
                var (world,map,index,objects)=Fixture(groups,RenderGroupRole.Component,false);
                var scene=Scene(world); var pieces=new List<Static>();
                for(int g=range.Item1;g<=range.Item2;g++)
                {
                    int offset=g-range.Item1;
                    var piece=new Static(world){Graphic=(ushort)g,X=(ushort)(20+offset),Y=(ushort)(27-offset),Z=0};
                    map.GetChunk(piece.X,piece.Y,false).AddGameObject(piece,piece.X&7,piece.Y&7); pieces.Add(piece);
                }
                var stamps=new List<sbyte[]>();
                foreach(var seed in pieces)
                {
                    foreach(var p in pieces) p.FoliageIndex=0;
                    typeof(GameScene).GetMethod("IsFoliageUnion",Private)!.Invoke(scene,[seed.Graphic,(int)seed.X,(int)seed.Y,(int)seed.Z]);
                    var actual=pieces.Select(p=>p.FoliageIndex).ToArray();
                    Assert.All(actual,stamp=>Assert.Equal((sbyte)7,stamp));
                    stamps.Add(actual);
                }
                unions.Add(new{metadata,groups,first=range.Item1,last=range.Item2,stamps});
            }
            string output=Environment.GetEnvironmentVariable("VMETA_REVIEW_OUTPUT")!;
            if (!string.IsNullOrEmpty(output)) System.IO.File.WriteAllText(output,JsonSerializer.Serialize(new{rows,unions},new JsonSerializerOptions{WriteIndented=true}));
        }
        finally {Settings.GlobalSettings=oldSettings;Chunk.StaticTileData=oldTiles;MobileWallOrder.SpritesForTests=oldSprites;array.SetValue(null,oldArray);}
    }
}
