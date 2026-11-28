using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderContinuityStepGeometryTests
{
    [Theory]
    [InlineData(false,false,false)] [InlineData(false,false,true)]
    [InlineData(false,true,false)] [InlineData(false,true,true)]
    [InlineData(true,false,false)] [InlineData(true,false,true)]
    [InlineData(true,true,false)] [InlineData(true,true,true)]
    public void StepContinuityCannotWidenEitherOriginsDirectTiles(bool metadata,bool groups,bool reverse)
    {
        var oldSettings=Settings.GlobalSettings; var oldTiles=Chunk.StaticTileData;
        var oldSprites=MobileWallOrder.SpritesForTests;
        try
        {
            Settings.GlobalSettings=new Settings { RenderMetadata=metadata,RenderGroupMetadata=groups };
            var tiles=new StaticTiles[65536]; tiles[42].Flags=TileFlag.Wall; tiles[42].Height=20;
            Chunk.StaticTileData=tiles; MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+43];
            var world=new World(); var map=new ClassicUO.Game.Map.Map(world,0,8,8); map.LoadEmptyChunkForTest(2,2);
            const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var catalog=new RenderGroupCatalog([new RenderGroupTemplate(7,[
                new(42,1,0,50,RenderGroupRole.Continuity,4),new(42,1,2,0,RenderGroupRole.Continuity,4)])]);
            var keys=new PlacementKey[] {new(0,21,20,50,42,0),new(0,21,22,0,42,0)};
            var rows=keys.Select((k,i)=>new RenderPlacementRecord(k,1,7,(ushort)i,hash)).ToArray();
            var sources=keys.Select((k,i)=>(k,i)).ToDictionary(p=>(p.k.Block,p.i),p=>p.k);
            var index=new RenderGroupIndex(catalog,new(0,catalog,rows),groups,_=>hash,sourceKeys:sources);
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(map,index);
            index.LoadBlock(keys[0].Block,hash);
            foreach(int i in reverse?new[]{1,0}:new[]{0,1})
            {
                var k=keys[i];var obj=new Static(world) { Graphic=42,X=k.X,Y=k.Y,Z=k.Z };
                index.BindSourceObject(obj,k.Block,i);map.GetChunk(k.X,k.Y,false).AddGameObject(obj,k.X&7,k.Y&7);
            }
            foreach(bool returning in reverse?new[]{true,false}:new[]{false,true})
            {
                var scan=new MobileWallOrder.Scan();
                MobileWallOrder.ScanStep(map,returning?21:20,returning?21:20,0,
                    new Vector3(0,returning?-4:4,0),21,21,ref scan);
                var wall=Assert.Single(scan.Walls.Take(scan.Count),w=>w.X==21 && w.Y==22);
                Assert.Equal(-44,wall.Lo); Assert.Equal(-28,wall.Hi);
                var seed=Assert.Single(scan.Walls.Take(scan.Count),w=>w.X==21 && w.Y==20);
                Assert.Equal(28,seed.Lo); Assert.Equal(44,seed.Hi);
            }
        }
        finally { Settings.GlobalSettings=oldSettings; Chunk.StaticTileData=oldTiles; MobileWallOrder.SpritesForTests=oldSprites; }
    }
}
