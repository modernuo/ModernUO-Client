using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderContinuityTests : IDisposable
{
    private readonly ClassicUO.Configuration.Settings _savedSettings = ClassicUO.Configuration.Settings.GlobalSettings;

    public RenderContinuityTests()
        => ClassicUO.Configuration.Settings.GlobalSettings = new() { RenderMetadata = true, RenderGroupMetadata = true };

    public void Dispose() => ClassicUO.Configuration.Settings.GlobalSettings = _savedSettings;

    [Fact]
    public void CachedScanSeesExplicitMemberWhenAnInitiallyUnloadedChunkArrives()
    {
        var saved=ClassicUO.Game.Map.Chunk.StaticTileData;
        var oldRule=MobileWallOrder.OverrideForTests; var oldDepth=DepthModel.OverrideForTests;
        var oldSprites=MobileWallOrder.SpritesForTests;
        var cache=new ClassicUO.Game.MobileFrameCache();
        try
        {
            var data=new ClassicUO.Assets.StaticTiles[65536]; data[42].Flags=ClassicUO.Assets.TileFlag.Wall; data[42].Height=20;
            ClassicUO.Game.Map.Chunk.StaticTileData=data;
            MobileWallOrder.OverrideForTests=true; DepthModel.OverrideForTests=false;
            MobileWallOrder.SpritesForTests=new SpriteEntry[PackConst.StaticSpriteBase+44];
            var world=new ClassicUO.Game.World(); var map=new ClassicUO.Game.Map.Map(world,0,8,8);
            map.LoadEmptyChunkForTest(2,2);
            var f=new RenderGroupConsumerFixture(true,new(42,2,2,0,RenderGroupRole.Continuity,4),new(42,5,2,0,RenderGroupRole.Continuity,4));
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(map,f.Index);
            f.BindObjects(key => new ClassicUO.Game.GameObjects.Static(world) { Graphic=42,X=key.X,Y=key.Y,Z=0 });
            map.GetChunk(22,22,false).AddGameObject((ClassicUO.Game.GameObjects.Static)f.Objects[0],6,6);
            f.Index.UnloadBlock(f.Keys[1].Block);
            cache.Wall=MobileWallOrder.Resolve(map,1,21,21,0,Microsoft.Xna.Framework.Vector3.Zero,cache,false);
            Assert.DoesNotContain(cache.Wall.Walls.Take(cache.Wall.Count),w => w.X==25);
            map.LoadEmptyChunkForTest(3,2);
            map.GetChunk(25,22,false).AddGameObject((ClassicUO.Game.GameObjects.Static)f.Objects[1],1,6);
            f.Index.LoadBlock(f.Keys[1].Block,RenderGroupConsumerFixture.Hash);
            f.Index.BindSourceObject(f.Objects[1],f.Keys[1].Block,1);
            var actual=MobileWallOrder.Resolve(map,1,21,21,0,Microsoft.Xna.Framework.Vector3.Zero,cache,false);
            cache.Wall=actual;
            Assert.Contains(actual.Walls.Take(actual.Count),w => w.X==25 && w.Y==22);
            ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
            {
                for(int i=0;i<10000;i++) cache.Wall=MobileWallOrder.Resolve(map,1,21,21,0,Microsoft.Xna.Framework.Vector3.Zero,cache,false);
            });
        }
        finally
        {
            MobileWallOrder.Forget(cache);
            ClassicUO.Game.Map.Chunk.StaticTileData=saved; MobileWallOrder.OverrideForTests=oldRule;
            DepthModel.OverrideForTests=oldDepth; MobileWallOrder.SpritesForTests=oldSprites;
        }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(true,true)]
    public void SharedWallScanVisitsExplicitCounterAcrossGapWithoutJoiningAdjacentTable(bool enabled, bool furniture)
    {
        var saved=ClassicUO.Game.Map.Chunk.StaticTileData;
        try
        {
            var data=new ClassicUO.Assets.StaticTiles[65536];
            data[42].Flags=data[43].Flags=furniture?0:ClassicUO.Assets.TileFlag.Wall; data[42].Height=data[43].Height=20;
            ClassicUO.Game.Map.Chunk.StaticTileData=data;
            var world=new ClassicUO.Game.World();
            var map=new ClassicUO.Game.Map.Map(world,0,8,8); map.LoadEmptyChunkForTest(2,2);
            var f=new RenderGroupConsumerFixture(enabled,new(42,1,1,0,RenderGroupRole.Continuity,4),new(42,3,1,0,RenderGroupRole.Continuity,4));
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(map,f.Index);
            f.BindObjects(key =>
            {
                var obj=new ClassicUO.Game.GameObjects.Static(world) { Graphic=key.OriginalGraphic,X=key.X,Y=key.Y,Z=key.Z };
                map.GetChunk(key.X,key.Y,false).AddGameObject(obj,key.X&7,key.Y&7);
                return obj;
            });
            var neighbour=new ClassicUO.Game.GameObjects.Static(world) { Graphic=43,X=22,Y=21,Z=0 };
            map.GetChunk(22,21,false).AddGameObject(neighbour,6,5);
            var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,20,20,0,ref scan);
            Assert.Equal(enabled || !furniture,scan.Walls.Take(scan.Count).Any(w => w.X==23 && w.Y==21));
            Assert.Equal(!enabled && !furniture,scan.Walls.Take(scan.Count).Any(w => w.X==22 && w.Y==21));
        }
        finally { ClassicUO.Game.Map.Chunk.StaticTileData=saved; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContinuousCounterDoesNotJoinAdjacentTableOrDifferentSocket(bool enabled)
    {
        var a=RenderEnclosureTests.Binding(1,RenderGroupRole.Continuity,4);
        var b=RenderEnclosureTests.Binding(1,RenderGroupRole.Continuity,4,1);
        Assert.Equal(enabled,RenderGroupRelations.Continuous(enabled,a,b));
        Assert.False(RenderGroupRelations.Continuous(enabled,a,b with { Group = new(false,0,2) }));
        Assert.False(RenderGroupRelations.Continuous(enabled,a,b with { Facts = b.Facts with { Socket = 5 } }));
        Assert.False(RenderGroupRelations.Continuous(enabled,a,b with { Facts = b.Facts with { Role = RenderGroupRole.Component } }));
    }
}
