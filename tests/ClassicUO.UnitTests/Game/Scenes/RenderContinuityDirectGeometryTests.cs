using System.Reflection;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderContinuityDirectGeometryTests
{
    [Theory]
    [InlineData(false,false,false,1)] [InlineData(false,false,true,1)]
    [InlineData(false,true,false,1)] [InlineData(false,true,true,1)]
    [InlineData(true,false,false,1)] [InlineData(true,false,true,1)]
    [InlineData(true,true,false,1)] [InlineData(true,true,true,1)]
    [InlineData(false,false,false,2)] [InlineData(false,false,true,2)]
    [InlineData(false,true,false,2)] [InlineData(false,true,true,2)]
    [InlineData(true,false,false,2)] [InlineData(true,false,true,2)]
    [InlineData(true,true,false,2)] [InlineData(true,true,true,2)]
    public void HighSeedMustNotWidenAnotherDirectTilesWall(bool metadata, bool groups, bool reverse, int targetY)
    {
        var oldSettings=Settings.GlobalSettings;
        var oldTiles=Chunk.StaticTileData;
        var oldSprites=MobileWallOrder.SpritesForTests;
        try
        {
            Settings.GlobalSettings=new Settings { RenderMetadata=metadata,RenderGroupMetadata=groups };
            var tiles=new StaticTiles[65536];
            tiles[42].Flags=TileFlag.Wall; tiles[42].Height=20; Chunk.StaticTileData=tiles;
            MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
            var world=new World();
            var map=new ClassicUO.Game.Map.Map(world,0,8,8); map.LoadEmptyChunkForTest(2,2);
            const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var catalog=new RenderGroupCatalog([new RenderGroupTemplate(7,[
                new(42,1,0,50,RenderGroupRole.Continuity,4),
                new(42,0,(short)targetY,0,RenderGroupRole.Continuity,4)])]);
            var keys=new PlacementKey[] {new(0,21,20,50,42,0),new(0,20,(ushort)(20+targetY),0,42,0)};
            var rows=keys.Select((key,i)=>new RenderPlacementRecord(key,1,7,(ushort)i,hash)).ToArray();
            var sources=keys.Select((key,i)=>(key,i)).ToDictionary(p=>(p.key.Block,p.i),p=>p.key);
            var index=new RenderGroupIndex(catalog,new(0,catalog,rows),groups,_=>hash,sourceKeys:sources);
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(map,index);
            var objects=keys.Select(key=>new Static(world) { Graphic=key.OriginalGraphic,X=key.X,Y=key.Y,Z=key.Z }).ToArray();
            index.LoadBlock(keys[0].Block,hash);
            foreach(int i in reverse?new[]{1,0}:new[]{0,1})
            {
                var obj=objects[i];
                index.BindSourceObject(obj,keys[i].Block,i);
                map.GetChunk(obj.X,obj.Y,false).AddGameObject(obj,obj.X&7,obj.Y&7);
            }
            var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,20,20,0,ref scan);
            var walls=scan.Walls.Take(scan.Count).Select(w=>new {w.X,w.Y,w.Z,w.Graphic,w.D,w.Lo,w.Hi,w.Floor}).ToArray();
            string output=Environment.GetEnvironmentVariable("VMETA_REVIEW_OUTPUT")!;
            if (!string.IsNullOrEmpty(output)) System.IO.File.WriteAllText(output+$"-direct-{metadata}-{groups}-{reverse}-{targetY}.json",
                JsonSerializer.Serialize(walls,new JsonSerializerOptions {WriteIndented=true}));
            var wall=Assert.Single(walls);
            Assert.Equal((short)(-22*targetY-22),wall.Lo);
            Assert.Equal((short)(-22*targetY-6),wall.Hi);
        }
        finally
        {
            Settings.GlobalSettings=oldSettings; Chunk.StaticTileData=oldTiles; MobileWallOrder.SpritesForTests=oldSprites;
        }
    }
}
