using System;
using System.Linq;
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
public sealed class RenderStaticClipTests : IDisposable
{
    private readonly StaticTiles[] _saved = Chunk.StaticTileData;
    public RenderStaticClipTests()
    {
        Chunk.StaticTileData = new StaticTiles[65536];
        Chunk.StaticTileData[42].Flags = TileFlag.Wall | TileFlag.Impassable;
        Chunk.StaticTileData[42].Height = 20;
    }
    public void Dispose()
    {
        Chunk.StaticTileData = _saved;
        StaticClipResolver.ResolverForTests = null;
        MobileWallOrder.SpritesForTests = null;
        MobileWallOrder.OverrideForTests = null;
        DepthModel.OverrideForTests = null;
    }
    private static RenderMetadata Metadata(params RenderWallFace[] faces) => new(RenderMetadata.Empty,
        new RenderClips([new(42, RenderContext.World, new() { Fields = ClipVisualFields.Faces, Faces = new(faces) })]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Authored_east_face_does_not_inherit_left_trim_orientation(bool enabled)
    {
        var metadata = Metadata(new RenderWallFace(new(256,0),new(256,256)));
        StaticClipResolver.ResolverForTests = new RenderFactResolver(metadata, enabled);
        var sprites = new SpriteEntry[PackConst.StaticSpriteBase + 43];
        sprites[PackConst.StaticSpriteBase + 42] = new() { Page=0, OrigW=100, OrigH=90, TrimX=0, W=20, H=90 };
        MobileWallOrder.SpritesForTests = sprites;
        var world = new World(); var map = new TileMap(world,0,8,8);
        map.LoadEmptyChunkForTest(1,1);
        var chunk = map.GetChunk(11,10,false);
        chunk.AddGameObject(new Static(world) { Graphic=42, X=11,Y=10,Z=0 },3,2);
        var scan = new MobileWallOrder.Scan();
        MobileWallOrder.ScanAt(map,10,10,0,ref scan);
        Assert.Equal(enabled ? 1 : 0,scan.Count);
        if (enabled) { Assert.Equal(22,scan.Walls[0].Lo); Assert.Equal(44,scan.Walls[0].Hi); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shared_resolution_is_allocation_free(bool enabled)
    {
        var resolver = new RenderFactResolver(Metadata(new RenderWallFace(new(0,256),new(256,256))), enabled);
        AllocationAssert.Zero(() => {
            var clip = StaticClipResolver.Resolve(resolver,42,42);
            _ = clip.HasFaces;
        }, operationsPerBatch: 1000);
    }

    [Fact]
    public void Unsupported_faces_and_static_slices_refuse_instead_of_approximating()
    {
        Assert.Throws<System.IO.InvalidDataException>(() => RenderClipSupport.Validate(Metadata(new RenderWallFace(new(0,0),new(256,256))).Clips));
        var profiles = new RenderProfiles([new(3, slices:[new(0,0,20,20,0,0)])]);
        var clips = new RenderClips([new(42,RenderContext.World,new(){Fields=ClipVisualFields.Profile,Profile=3})],profiles);
        Assert.Throws<System.IO.InvalidDataException>(() => RenderClipSupport.Validate(clips));
    }

    [Theory]
    [InlineData(0, 20, 0, 1)] // easel/furniture with a visual extent independent of tile height
    [InlineData(0, 0, 0, 0)] // explicit flat/rug
    [InlineData(2, 20, 2, 0)] // low walkable step/altar
    [InlineData(20, 40, 2, 1)] // higher furniture cannot be stepped on
    [InlineData(20, 40, 0, 1)]
    public void Cover_intent_preserves_canonical_climbability(int height,int cover,int surface,int count)
    {
        Chunk.StaticTileData[42].Height=(byte)height;
        Chunk.StaticTileData[42].Flags=surface!=0?TileFlag.Surface:TileFlag.Impassable;
        var metadata=new RenderMetadata(RenderMetadata.Empty,new RenderClips([new(42,RenderContext.World,
            new(){Fields=ClipVisualFields.Cover,Cover=new(0,cover)})]));
        StaticClipResolver.ResolverForTests=new RenderFactResolver(metadata,true);
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        var chunk=map.GetChunk(11,10,false);
        chunk.AddGameObject(new Static(world){Graphic=42,X=11,Y=10,Z=0},3,2);
        var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,10,10,0,ref scan);
        Assert.Equal(count,scan.Count);
        Assert.Equal((byte)height,Chunk.StaticTileData[42].Height);
    }

    [Fact]
    public void Post_keeps_both_authored_faces_and_does_not_extend_scan_reach()
    {
        var metadata=Metadata(new RenderWallFace(new(256,0),new(256,256)),new RenderWallFace(new(0,256),new(256,256)));
        StaticClipResolver.ResolverForTests=new RenderFactResolver(metadata,true);
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        var chunk=map.GetChunk(11,11,false);
        chunk.AddGameObject(new Static(world){Graphic=42,X=11,Y=11,Z=0},3,3);
        var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,10,10,0,ref scan);
        Assert.Equal(2,scan.Count);
        Assert.Equal(new[]{0,-22},scan.Walls.AsSpan(0,scan.Count).ToArray().Select(w=>(int)w.Lo).ToArray());
        chunk.AddGameObject(new Static(world){Graphic=42,X=14,Y=14,Z=0},6,6);
        var after=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,10,10,0,ref after);
        Assert.True(scan.SameAs(after));
        Assert.Equal(3,MobileWallOrder.SegmentReach);
    }

    [Fact]
    public void Intersecting_segment_visits_keep_each_distinct_post_face_once()
    {
        var metadata=Metadata(new RenderWallFace(new(256,0),new(256,256)),new RenderWallFace(new(0,256),new(256,256)));
        StaticClipResolver.ResolverForTests=new RenderFactResolver(metadata,true);
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        foreach (var (x,y) in new[]{(11,11),(12,10),(12,11)})
            map.GetChunk(x,y,false).AddGameObject(new Static(world){Graphic=42,X=(ushort)x,Y=(ushort)y,Z=0},x&7,y&7);
        var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,10,10,0,ref scan);
        var target=scan.Walls.AsSpan(0,scan.Count).ToArray().Where(w=>w.X==12 && w.Y==11).OrderBy(w=>w.Lo).ToArray();
        Assert.Equal(2,target.Length);
        Assert.Equal((short)0,target[0].Lo); Assert.Equal((short)22,target[0].Hi);
        Assert.Equal((short)22,target[1].Lo); Assert.Equal((short)44,target[1].Hi);
    }

    [Fact]
    public void North_faces_and_orphan_origins_refuse_until_scan_contract_supports_them()
    {
        Assert.Throws<System.IO.InvalidDataException>(()=>RenderClipSupport.Validate(Metadata(new RenderWallFace(new(0,0),new(256,0))).Clips));
        var clips=new RenderClips([new(42,RenderContext.World,new(){Fields=ClipVisualFields.Origin,Origin=new(1,0)})]);
        Assert.Throws<System.IO.InvalidDataException>(()=>RenderClipSupport.Validate(clips));
    }

    [Fact]
    public void Shifted_rectangular_footprint_uses_map_units_and_validates_overlay_closure()
    {
        var profiles=new RenderProfiles([new(7,footprint:[new(64,0),new(192,0),new(192,128),new(64,128)])]);
        var clips=new RenderClips([new(42,RenderContext.World,new(){Fields=ClipVisualFields.Profile|ClipVisualFields.Origin,
            Profile=7,Origin=new(32,16)})],profiles);
        RenderClipSupport.Validate(clips);
        var resolver=new RenderFactResolver(new RenderMetadata(RenderMetadata.Empty,clips),true);
        var clip=StaticClipResolver.Resolve(in resolver,42,42);
        clip.Footprint(out int lo,out int hi);
        Assert.Equal(-5,lo); Assert.Equal(18,hi);
        var invalid=new RenderClips([..clips.Records.ToArray(),new(43,RenderContext.World,
            new(){Fields=ClipVisualFields.Origin,Origin=new(256,0)})],profiles);
        Assert.Throws<System.IO.InvalidDataException>(()=>RenderClipSupport.Validate(invalid));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Furniture_footprint_changes_cap_columns_without_art_or_gameplay_height_changes(bool enabled)
    {
        Chunk.StaticTileData[42].Flags=TileFlag.Impassable;
        var profiles=new RenderProfiles([new(7,footprint:[new(64,0),new(192,0),new(192,128),new(64,128)])]);
        var metadata=new RenderMetadata(RenderMetadata.Empty,new RenderClips([new(42,RenderContext.World,
            new(){Fields=ClipVisualFields.Profile,Profile=7})],profiles));
        StaticClipResolver.ResolverForTests=new RenderFactResolver(metadata,enabled);
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        map.GetChunk(11,10,false).AddGameObject(new Static(world){Graphic=42,X=11,Y=10,Z=0},3,2);
        var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanAt(map,10,10,0,ref scan);
        Assert.Equal(1,scan.Count);
        Assert.Equal((short)(enabled?16:0),scan.Walls[0].Lo);
        Assert.Equal((short)(enabled?39:44),scan.Walls[0].Hi);
        Assert.Equal((byte)20,Chunk.StaticTileData[42].Height);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_door_beside_head_retains_side_exclusion_with_authored_faces(bool enabled)
    {
        Chunk.StaticTileData[42].Flags=TileFlag.Door|TileFlag.Impassable;
        var metadata=Metadata(new RenderWallFace(new(256,0),new(256,256)),new RenderWallFace(new(0,256),new(256,256)));
        StaticClipResolver.ResolverForTests=new RenderFactResolver(metadata,enabled);
        var world=new World(); var map=new TileMap(world,0,8,8); map.LoadEmptyChunkForTest(1,1);
        map.GetChunk(11,9,false).AddGameObject(new Static(world){Graphic=42,X=11,Y=9,Z=0},3,1);
        var scan=new MobileWallOrder.Scan(); MobileWallOrder.ScanSides(map,10,10,0,0,0,0,false,ref scan);
        Assert.Equal(0,scan.Count);
    }

#if CUO_DEVTOOLS
    [Fact]
    public void Checker_accepts_correct_geometry_and_detects_removed_authored_face()
    {
        var resolver=new RenderFactResolver(Metadata(new RenderWallFace(new(256,0),new(256,256))),true);
        var actual=StaticClipResolver.Resolve(in resolver,42,42);
        long before=global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.Mismatches;
        global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.EnabledForTests=true;
        try
        {
            global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.Observe(in resolver,42,42,in actual);
            Assert.Equal(before,global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.Mismatches);
            var mutant=new ResolvedStaticClip(default,null);
            global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.Observe(in resolver,42,42,in mutant);
            Assert.Equal(before+1,global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.Mismatches);
        }
        finally {global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.EnabledForTests=null;}
    }
#endif
}
