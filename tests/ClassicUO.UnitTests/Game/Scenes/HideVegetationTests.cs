using System;
using System.Collections.Generic;
using System.Reflection;
using Uo.Render;
using Uo.Pack;
using ClassicUO.Game.Managers;
using System.Runtime.CompilerServices;
using System.Linq;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

// "Hide vegetation" against statics the chunk mesh and the GPU bake would draw without asking the option.
[Collection("SpanBuffersCollection")]
public sealed class HideVegetationTests : IDisposable
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const ushort PLANT = 42, OTHER = 45, TWIN = 46; // PLANT: classified Vegetation by the session's metadata

    private readonly RenderStaticIntegrationTests.Session _session = new(true);
    private readonly StaticTiles[] _savedTiles = Chunk.StaticTileData;
    private readonly Profile _profile = ProfileManager.CurrentProfile;
    private readonly bool _pickSkip = PickSkip.Off;
    private readonly World _world = new();
    private readonly Chunk _chunk;
    private readonly GameScene _scene;
    private readonly RecordingGfxDevice _gfx = new() { Record = false };
    private uint _frame = 100;

    public HideVegetationTests()
    {
        var seam = _session.Seam;
        Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData;
        seam.ResidentArt(PLANT, 44, 60);
        seam.ResidentArt(OTHER, 44, 60);
        seam.ResidentArt(TWIN, 44, 60);
        _profile.UseCircleOfTransparency = false;
        PickSkip.Off = false; // a fill of another test may have left the mouse outside the world
        _world.CreatePlayer(1);
        _chunk = Chunk.Create(_world, 0, 0);
        _scene = new GameScene(_world);
        Set("_minPixel", new Vector2(-4000, -4000));
        Set("_maxPixel", new Vector2(4000, 4000));
        Set("_maxZ", (sbyte)127);
        Set("_maxGroundZ", (sbyte)127);
    }

    public void Dispose()
    {
        Chunk.StaticTileData = _savedTiles;
        PickSkip.Off = _pickSkip;
        _session.Dispose();
    }

    private Static Place(ushort graphic, int x)
    {
        var st = Static.Create(_world, graphic, 0, 0);
        st.X = (ushort)x;
        st.Y = 1;
        _chunk.AddGameObject(st, x, 1);
        st.AlphaHue = 0xFF;
        st.UpdateRealScreenPosition(0, 0);
        return st;
    }

    private void Build() => _chunk.Mesh.Build(_chunk, _world, _gfx);

    private bool Drawn(Static st, bool skipBaked)
    {
        Set("_drawFrame", ++_frame);
        typeof(GameScene).GetMethod("AddTileToRenderListCore", Fields).MakeGenericMethod(typeof(NormalTraversal))
            .Invoke(_scene, new object[] { st, false, 150, _chunk, skipBaked, false, false, false });
        return st.DrawnFrame == _frame;
    }

    private static bool GpuBaked(Static st) =>
        (bool)typeof(GameScene).GetMethod("IsGpuBaked", Fields).Invoke(null, new object[] { st });

    private void Set(string name, object value) => typeof(GameScene).GetField(name, Fields).SetValue(_scene, value);

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Full_Walk_Over_The_Built_Mesh_Draws_A_Plant_Only_With_The_Option_Off(bool hide)
    {
        _profile.HideVegetation = hide;
        Static plant = Place(PLANT, 1), other = Place(OTHER, 2);
        Assert.True(plant.IsVegetation);
        Assert.False(other.IsVegetation);

        Build();

        // the stamp the GPU pass reads, and the Legacy mesh's visible bit
        Assert.Equal(!hide, Drawn(plant, skipBaked: false));
        Assert.True(Drawn(other, skipBaked: false));
        Assert.Equal(!hide, plant.InChunkMesh);
        Assert.True(other.InChunkMesh);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Reduced_Walk_Leaves_A_Plant_To_The_Bake_Only_With_The_Option_Off(bool hide)
    {
        _profile.HideVegetation = hide;
        Static plant = Place(PLANT, 1), other = Place(OTHER, 2);

        Build();

        Assert.Equal(!hide, GpuBaked(plant));
        Assert.True(GpuBaked(other));
        Assert.False(Drawn(plant, skipBaked: true));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void The_Gpu_Bake_Leaves_Out_Exactly_The_Hidden_Plants(bool hide)
    {
        var data = _session.Seam.Game.UO.FileManager.TileData.StaticData;
        bool[] omit = hide ? StaticBakeInputs.HiddenPlants(Season.Summer, data) : null;

        if (hide)
        {
            Assert.True(omit[PLANT]);
            Assert.False(omit[OTHER]);
        }

        Assert.Equal(hide ? [OTHER] : [PLANT, OTHER], Baked(omit, TwoTiles).Select(b => b.Graphic).Order());
    }

    [Fact]
    public void A_Movable_Plant_Is_Neither_Left_Out_Of_The_Bake_Nor_Of_The_Mesh()
    {
        var data = _session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[PLANT].Flags = TileFlag.MultiMovable;
        _profile.HideVegetation = true;
        Static plant = Place(PLANT, 1);

        Build();

        Assert.True(plant.InChunkMesh);
        Assert.False(StaticBakeInputs.HiddenPlants(Season.Summer, data)[PLANT]);
    }

    [Fact]
    public void A_Switch_During_Play_Makes_Built_Meshes_Stale_Both_Ways()
    {
        _profile.HideVegetation = false;
        Static plant = Place(PLANT, 1);
        Build();

        foreach (bool hide in new[] { true, false })
        {
            _profile.HideVegetation = hide;
            Assert.True(Stale());
            Build(); // as the fill loop does for a stale mesh
            Assert.False(Stale());
            Assert.Equal(!hide, plant.InChunkMesh);
            Assert.Equal(!hide, Drawn(plant, skipBaked: false));
        }
    }

    // The plant sits on an earlier tile and is the first use of its texture, which one of two overlapping statics of equal
    // depth shares: leaving it out of the texture order would draw the two the other way round.
    // The mouse takes the later one of the tile whatever the texture order (pick_drawn_order's compare too), so what is
    // picked is what is seen only where the textures come in tile order; that does not depend on this option.
    [Theory]
    [InlineData(OTHER)] [InlineData(TWIN)]
    public void Leaving_A_Plant_Out_Keeps_The_Order_And_The_Pick_Of_The_Others(int plantsTextureMate)
    {
        var seam = _session.Seam;
        var texture = GameSeam.TextureWithoutDevice();
        seam.Game.UO.Arts.SetResidentForTests(PLANT, texture, 44, 60);
        seam.Game.UO.Arts.SetResidentForTests((uint)plantsTextureMate, texture, 44, 60);
        var picker = (PixelPicker)seam.Game.UO.Arts.GetType().GetField("_picker", Fields).GetValue(seam.Game.UO.Arts);
        picker.Set(OTHER, 44, 60, Enumerable.Repeat(uint.MaxValue, 44 * 60).ToArray());
        picker.Set(TWIN, 44, 60, Enumerable.Repeat(uint.MaxValue, 44 * 60).ToArray());
        Place(PLANT, 0);
        Static first = Place(OTHER, 2), second = Place(TWIN, 2);
        Assert.Equal(first.CalculateDepthZ(), second.CalculateDepthZ());
        var mouse = SelectedObject.TranslatedMousePositionByViewport;
        var selected = SelectedObject.Object;

        try
        {
            SelectedObject.TranslatedMousePositionByViewport = first.RealScreenPosition + new Point(22, 10);
            var seen = new List<(bool FirstOnTop, object Picked)>();

            foreach (bool hide in new[] { false, true, false })
            {
                _profile.HideVegetation = hide;
                Build();
                SelectedObject.Object = null;
                PickDrawnOrder.BeginWalk();
                Assert.True(Drawn(first, skipBaked: false));
                Assert.True(Drawn(second, skipBaked: false));
                seen.Add((first.MeshSpriteIndex > second.MeshSpriteIndex, SelectedObject.Object));
            }

            Assert.Equal(seen[0], seen[1]);
            Assert.Equal(seen[0], seen[2]);
            // equal depth: the one submitted later is on top
            Assert.Equal(plantsTextureMate == TWIN, seen[0].FirstOnTop);
            Assert.Same(second, seen[0].Picked);
        }
        finally
        {
            SelectedObject.TranslatedMousePositionByViewport = mouse;
            SelectedObject.Object = selected;
        }
    }

    // The baker ranks equal statics of a tile; the rank is in the depth key and in what the explicit tie order reads.
    [Fact]
    public void The_Bake_Gives_The_Others_The_Same_Rank_Without_The_Plant()
    {
        StaticCell[] pile = [new() { Graphic = PLANT, X = 1, Y = 1 }, new() { Graphic = OTHER, X = 1, Y = 1 }, new() { Graphic = TWIN, X = 1, Y = 1 }];
        var hidden = StaticBakeInputs.HiddenPlants(Season.Summer, _session.Seam.Game.UO.FileManager.TileData.StaticData);

        Assert.Equal(Baked(null, pile).Where(b => b.Graphic != PLANT), Baked(hidden, pile));
    }

    [Fact]
    public void A_Tie_Reference_Never_Uses_A_Mesh_Built_With_The_Other_Option()
    {
        var map = new ClassicUO.Game.Map.Map(_world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(_world, map);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        typeof(GameController).GetField("<Gfx>k__BackingField", Fields)?.SetValue(_session.Seam.Game, _gfx);

        foreach (bool hide in new[] { true, false })
        {
            _profile.HideVegetation = !hide;
            chunk.Mesh.Build(chunk, _world, _gfx);
            _profile.HideVegetation = hide;
            long revision = (long)typeof(GameScene).GetMethod("TieRevision", Fields).Invoke(_scene, [0, 0]);
            Assert.Equal(-1, revision); // a cached key would hold indices of the other build

            var got = map.GetChunkForTieReference(0, 0);
            Assert.True(got == null || got.Mesh.BuiltHidesVegetation == hide);
            Assert.True(got != null || chunk.Mesh.IsDirty);
        }
    }

    // Only statics and multi pieces are plants to this option: an item on the ground was put there by the server.
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void A_Plant_Item_On_The_Ground_Stays_Visible_And_Pickable(bool skipBaked)
    {
        _profile.HideVegetation = true;
        var item = _world.Writer.UpsertWorldItem(0x40000001, PLANT, 0, 1, 2, 1, 0, 0, 0, 0, 0, out _, out _);
        var chunk = Chunk.Create(_world, 0, 0);
        chunk.AddGameObject(item, 2, 1);
        item.AllowedToDraw = true;
        _world.Ecs.Sync(item);
        item.AlphaHue = 0xFF;
        item.UpdateRealScreenPosition(0, 0);
        var picker = (PixelPicker)_session.Seam.Game.UO.Arts.GetType().GetField("_picker", Fields).GetValue(_session.Seam.Game.UO.Arts);
        picker.Set(PLANT, 44, 60, Enumerable.Repeat(uint.MaxValue, 44 * 60).ToArray());
        var mouse = SelectedObject.TranslatedMousePositionByViewport;
        var selected = SelectedObject.Object;

        try
        {
            SelectedObject.TranslatedMousePositionByViewport = item.RealScreenPosition + new Point(22, 22);
            SelectedObject.Object = null;
            PickDrawnOrder.BeginWalk();
            Set("_drawFrame", ++_frame);
            typeof(GameScene).GetMethod("AddTileToRenderListCore", Fields).MakeGenericMethod(typeof(NormalTraversal))
                .Invoke(_scene, [item, false, 150, chunk, skipBaked, false, true, false]);

            Assert.Equal(_frame, item.DrawnFrame);
            Assert.Same(item, SelectedObject.Object);
        }
        finally
        {
            SelectedObject.TranslatedMousePositionByViewport = mouse;
            SelectedObject.Object = selected;
        }
    }

    private bool Stale() =>
        _chunk.Mesh.BuiltForOtherOptions(DepthModel.On, WetSurfaceDepth.On, ChunkMesh.HidesVegetation(_profile));

    private static StaticCell[] TwoTiles => [new() { Graphic = PLANT, X = 1, Y = 1 }, new() { Graphic = OTHER, X = 2, Y = 1 }];

    // What the Gpu baker bakes for a block holding these statics: graphic, depth key, tie rank.
    private static (ushort Graphic, uint Depth, int Ordinal)[] Baked(bool[] omit, StaticCell[] statics)
    {
        var previous = BakeJob.Pack;
        string path = Path.Combine(Path.GetTempPath(), $"hide-vegetation-{Guid.NewGuid():N}.bin");
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            void SetPack(string field, object value) => typeof(PackSet).GetField(field, Fields).SetValue(pack, value);
            var sprites = new SpriteEntry[0x8000];
            sprites[0x4000 + PLANT] = sprites[0x4000 + OTHER] = new SpriteEntry { W = 40, H = 50, OrigW = 44, OrigH = 60 };
            SetPack("RegionBlocks", 1);
            SetPack("Sprites", sprites);
            SetPack("Texmaps", Array.Empty<SpriteEntry>());
            SetPack("Land", new[] { new LandTileData { PackFlags = TilePackFlags.NoDraw } });
            SetPack("Statics", new StaticTileData[0x4000]);
            SetPack("HueCount", 3000);
            SetPack("StaticOmit", omit);
            BakeJob.Pack = pack;

            RegionFile.Write(path, new RegionHeader { BlocksW = 1, BlocksH = 1 }, new[] { new BlockData(new LandCell[64], statics) }, false);
            var job = new BakeJob();
            job.SetTieMetadataEnabled(true);
            job.Regions[4] = new Region { BlocksW = 1, BlocksH = 1, Data = File.ReadAllBytes(path) };
            job.Run();
            return Enumerable.Range(0, job.Count)
                .Select(i => ((ushort)job.Keys[i], job.Instances[i].Depth, job.TieData[i].Ordinal)).ToArray();
        }
        finally
        {
            BakeJob.Pack = previous;
            File.Delete(path);
        }
    }
}
