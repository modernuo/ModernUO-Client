using System;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;
using TileMap = ClassicUO.Game.Map.Map;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class RenderClipSummaryTests : IDisposable
{
    private readonly StaticTiles[] _saved = Chunk.StaticTileData;
    public RenderClipSummaryTests()
    {
        Chunk.StaticTileData = new StaticTiles[65536];
        MobileWallOrder.OverrideForTests = true;
        DepthModel.OverrideForTests = false;
    }
    public void Dispose()
    {
        Chunk.StaticTileData = _saved; StaticClipResolver.ResolverForTests = null;
        MobileWallOrder.OverrideForTests = null; DepthModel.OverrideForTests = null;
    }
    private static RenderMetadata Metadata(int height) => new(RenderMetadata.Empty,
        new RenderClips([new(42,RenderContext.World,new(){Fields=ClipVisualFields.Cover,Cover=new(0,height)})]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cached_and_full_scans_agree_after_add_remove_owner_and_switch_changes(bool enabled)
    {
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        var chunk=map.GetChunk(11,10,false);
        StaticClipResolver.ResolverForTests=new RenderFactResolver(Metadata(40),enabled);
        var cache=new MobileFrameCache();
        void Same()
        {
            cache.Wall=MobileWallOrder.Resolve(map,1,10,10,0,Vector3.Zero,cache,false);
            var full=new MobileWallOrder.Scan();
            MobileWallOrder.FullScan(map,10,10,0,Vector3.Zero,10,10,false,true,full);
            Assert.True(cache.Wall.SameAs(full));
        }
        Same(); Assert.Equal(0,cache.Wall.Count);
        var obj=new Static(world){Graphic=42,X=11,Y=10,Z=0}; chunk.AddGameObject(obj,3,2);
        Same(); Assert.Equal(enabled?1:0,cache.Wall.Count);
        AllocationAssert.Zero(SameWithoutAllocations, operationsPerBatch:100);
        void SameWithoutAllocations() => cache.Wall=MobileWallOrder.Resolve(map,1,10,10,0,Vector3.Zero,cache,false);
        StaticClipResolver.ResolverForTests=new RenderFactResolver(Metadata(0),true);
        Same(); Assert.Equal(0,cache.Wall.Count);
        StaticClipResolver.ResolverForTests=new RenderFactResolver(Metadata(40),!enabled);
        Same(); Assert.Equal(enabled?0:1,cache.Wall.Count);
        obj.RemoveFromTile(); Same(); Assert.Equal(0,cache.Wall.Count);
        MobileWallOrder.Forget(cache);
    }

    [Fact]
    public void Season_rebuild_refreshes_cover_summary_even_with_unchanged_tile_height()
    {
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        var chunk=map.GetChunk(11,10,false);
        var obj=new Static(world){Graphic=42,X=11,Y=10,Z=0}; chunk.AddGameObject(obj,3,2);
        StaticClipResolver.ResolverForTests=new RenderFactResolver(Metadata(40),true);
        Assert.False(MobileWallOrder.Quiet(map,10,10,0,10,10,false));
        obj.Graphic=43; chunk.RebuildCaps();
        Assert.True(MobileWallOrder.Quiet(map,10,10,0,10,10,false));
    }

    [Fact]
    public void Pooled_chunk_reset_releases_the_previous_clip_session()
    {
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        var chunk=map.GetChunk(11,10,false);
        StaticClipResolver.ResolverForTests=new RenderFactResolver(Metadata(40),true);
        _=MobileWallOrder.Quiet(map,10,10,0,10,10,false);
        var owner=typeof(RenderClipSummary).GetField("_owner",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(owner.GetValue(chunk.ClipSummary));
        chunk.ResetCaps();
        Assert.Null(owner.GetValue(chunk.ClipSummary));
    }

    [Fact]
    public void Pooled_mobile_cache_forgets_the_previous_clip_session()
    {
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        StaticClipResolver.ResolverForTests=new RenderFactResolver(Metadata(40),true);
        var cache=new MobileFrameCache();
        cache.Wall=MobileWallOrder.Resolve(map,1,10,10,0,Vector3.Zero,cache,false);
        Assert.NotNull(cache.WallCache.ClipOwner);
        MobileWallOrder.Forget(cache);
        Assert.Null(cache.WallCache.ClipOwner);
    }
}
