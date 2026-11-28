using System.Reflection;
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
public class RenderContinuityRegressionTests
{
    const string Hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    [Theory]
    [InlineData(false,false,false)]
    [InlineData(false,false,true)]
    [InlineData(false,true,false)]
    [InlineData(false,true,true)]
    [InlineData(true,false,false)]
    [InlineData(true,false,true)]
    [InlineData(true,true,false)]
    [InlineData(true,true,true)]
    public void DuplicateSeedOccurrencesExpandBothDistinctGroups(bool metadata, bool groups, bool reverse)
    {
        var oldTiles=Chunk.StaticTileData; var oldSettings=Settings.GlobalSettings; var oldSprites=MobileWallOrder.SpritesForTests;
        try
        {
            Settings.GlobalSettings=new Settings{RenderMetadata=metadata,RenderGroupMetadata=groups};
            var tiles=new StaticTiles[65536];tiles[42].Height=20;Chunk.StaticTileData=tiles;
            MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
            var world=new World();var map=new ClassicUO.Game.Map.Map(world,0,8,8); map.LoadEmptyChunkForTest(2,2);
            var template=new RenderGroupTemplate(7,[new(42,1,1,0,RenderGroupRole.Continuity,4),
                new(42,3,1,0,RenderGroupRole.Continuity,4),new(42,1,3,0,RenderGroupRole.Continuity,4)]);
            var catalog=new RenderGroupCatalog([template]);
            var keys=new PlacementKey[]{new(0,21,21,0,42,0),new(0,21,21,0,42,1),new(0,23,21,0,42,0),new(0,21,23,0,42,0)};
            var rows=new RenderPlacementRecord[]{new(keys[0],1,7,0,Hash),new(keys[1],2,7,0,Hash),new(keys[2],1,7,1,Hash),new(keys[3],2,7,2,Hash)};
            var sources=keys.Select((key,i)=>(key,i)).ToDictionary(p=>(p.key.Block,p.i),p=>p.key);
            var index=new RenderGroupIndex(catalog,new(0,catalog,rows),groups,_=>Hash,sourceKeys:sources);
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",Private)!.SetValue(map,index);
            var objects=keys.Select(key=>new Static(world){Graphic=42,X=key.X,Y=key.Y,Z=key.Z}).ToArray();
            index.LoadBlock(keys[0].Block,Hash);
            foreach(int i in reverse?new[]{1,0,2,3}:new[]{0,1,2,3})
            {
                index.BindSourceObject(objects[i],keys[i].Block,i);
                map.GetChunk(keys[i].X,keys[i].Y,false).AddGameObject(objects[i],keys[i].X&7,keys[i].Y&7);
            }
            var scan=new MobileWallOrder.Scan();MobileWallOrder.ScanAt(map,20,20,0,ref scan);
            var found=scan.Walls.Take(scan.Count).Select(w=>$"{w.X},{w.Y}").Order().ToArray();
            Assert.Equal(metadata && groups,found.Contains("23,21"));
            Assert.Equal(metadata && groups,found.Contains("21,23"));
            ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
            {
                for (int i=0;i<10000;i++) MobileWallOrder.ScanAt(map,20,20,0,ref scan);
            });
        }
        finally {Chunk.StaticTileData=oldTiles;Settings.GlobalSettings=oldSettings;MobileWallOrder.SpritesForTests=oldSprites;}
    }

    [Theory]
    [InlineData(false,false,false)]
    [InlineData(false,false,true)]
    [InlineData(false,true,false)]
    [InlineData(false,true,true)]
    [InlineData(true,false,false)]
    [InlineData(true,false,true)]
    [InlineData(true,true,false)]
    [InlineData(true,true,true)]
    public void StackedMembersKeepTheSeedTilesOwnCapGeometry(bool metadata, bool groups, bool reverse)
    {
        var oldTiles=Chunk.StaticTileData; var oldSettings=Settings.GlobalSettings; var oldSprites=MobileWallOrder.SpritesForTests;
        try
        {
            Settings.GlobalSettings=new Settings { RenderMetadata=metadata, RenderGroupMetadata=groups };
            var tiles=new StaticTiles[65536]; tiles[42].Flags=TileFlag.Wall; tiles[42].Height=20; Chunk.StaticTileData=tiles;
            MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
            var world=new World(); var map=new ClassicUO.Game.Map.Map(world,0,8,8); map.LoadEmptyChunkForTest(2,2);
            var f=new RenderGroupConsumerFixture(groups,new(42,1,0,0,RenderGroupRole.Continuity,4),
                new(42,1,0,50,RenderGroupRole.Continuity,4));
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",Private)!.SetValue(map,f.Index);
            f.BindObjects(key=>new Static(world) { Graphic=42,X=key.X,Y=key.Y,Z=key.Z });
            foreach (int i in reverse?new[] {1,0}:new[] {0,1})
            {
                var obj=(Static)f.Objects[i];
                map.GetChunk(obj.X,obj.Y,false).AddGameObject(obj,obj.X&7,obj.Y&7);
            }
            var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,20,20,0,ref scan);
            var wall=Assert.Single(scan.Walls.Take(scan.Count));
            Assert.Equal((sbyte)0,wall.Z);
            Assert.Equal(28,wall.Lo);
            Assert.Equal(44,wall.Hi);
        }
        finally { Chunk.StaticTileData=oldTiles; Settings.GlobalSettings=oldSettings; MobileWallOrder.SpritesForTests=oldSprites; }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void HighSeedStillDiscoversLowerExplicitContinuation(bool metadata, bool groups)
    {
        var oldTiles=Chunk.StaticTileData;var oldSettings=Settings.GlobalSettings;var oldSprites=MobileWallOrder.SpritesForTests;
        try
        {
            Settings.GlobalSettings=new Settings{RenderMetadata=metadata,RenderGroupMetadata=groups};
            var tiles=new StaticTiles[65536];tiles[42].Flags=TileFlag.Wall;tiles[42].Height=20;Chunk.StaticTileData=tiles;
            MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
            var world=new World();var map=new ClassicUO.Game.Map.Map(world,0,8,8);map.LoadEmptyChunkForTest(2,2);
            var catalog=new RenderGroupCatalog([new RenderGroupTemplate(7,[new(42,1,1,50,RenderGroupRole.Continuity,4),new(42,2,1,0,RenderGroupRole.Continuity,4)])]);
            var keys=new PlacementKey[]{new(0,21,21,50,42,0),new(0,22,21,0,42,0)};
            var rows=keys.Select((key,i)=>new RenderPlacementRecord(key,1,7,(ushort)i,Hash)).ToArray();
            var sources=keys.Select((key,i)=>(key,i)).ToDictionary(p=>(p.key.Block,p.i),p=>p.key);
            var index=new RenderGroupIndex(catalog,new(0,catalog,rows),groups,_=>Hash,sourceKeys:sources);
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",Private)!.SetValue(map,index);
            index.LoadBlock(keys[0].Block,Hash);
            for(int i=0;i<keys.Length;i++)
            {
                var obj=new Static(world){Graphic=42,X=keys[i].X,Y=keys[i].Y,Z=keys[i].Z};
                index.BindSourceObject(obj,keys[i].Block,i);map.GetChunk(obj.X,obj.Y,false).AddGameObject(obj,obj.X&7,obj.Y&7);
            }
            var scan=new MobileWallOrder.Scan();MobileWallOrder.ScanAt(map,20,20,0,ref scan);
            var found=scan.Walls.Take(scan.Count).Select(w=>$"{w.X},{w.Y},{w.Z}").Order().ToArray();
            Assert.Contains("22,21,0",found);
        }
        finally {Chunk.StaticTileData=oldTiles;Settings.GlobalSettings=oldSettings;MobileWallOrder.SpritesForTests=oldSprites;}
    }
}
