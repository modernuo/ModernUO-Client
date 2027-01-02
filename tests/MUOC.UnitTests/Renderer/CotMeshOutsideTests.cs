using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.GameObjects;
using MUOC.Game.Map;
using MUOC.Game.Scenes;
using MUOC.Renderer;
using MUOC.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using Xunit.Abstractions;

namespace MUOC.UnitTests.Renderer;

// cot_gradient_mesh_outside: Legacy Gradient CoT routes every CoT-eligible meshed static in view to the transparent list;
// the switch keeps the ones outside the circle (alpha 255) on the chunk mesh. These count both on the production walk.
[Collection("AnimationRolls")]
public class CotMeshOutsideTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly ITestOutputHelper _out;

    public CotMeshOutsideTests(ITestOutputHelper output) => _out = output;

    private delegate bool Walk(GameScene scene, GameObject obj, bool handles, int maxZ, Chunk chunk, bool skipBaked,
        bool forcePosition, bool single, bool mergeTile);

    private sealed class Grid : IDisposable
    {
        // 5 x 5 chunks of 8 x 8 tiles, one wall (height 20, Z 0) per tile; the player stands on the middle tile at Z 0
        private const int CHUNKS = 5, ORIGIN = 16;
        public readonly Network.Packets.GameSeam Seam = new();
        private readonly Profile _profile = ProfileManager.CurrentProfile;
        private readonly (bool use, int type, int radius) _previous;
        private readonly bool _previousSwitch = Settings.GlobalSettings.CotGradientMeshOutside;
        public readonly GameScene Scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        public readonly List<Chunk> Chunks = new();
        public readonly List<Static> Statics = new();
        private readonly Walk _walk;
        private readonly FieldInfo _transparent = typeof(RenderLists).GetField("_transparentObjects", Fields)!;
        private readonly RenderLists _lists = new();
        private uint _frame = 100;
        private Point _offset;

        public Grid(int radius, bool on, TileFlag flags = TileFlag.None, int type = 1)
        {
            _previous = (_profile.UseCircleOfTransparency, _profile.CircleOfTransparencyType, _profile.CircleOfTransparencyRadius);
            _profile.UseCircleOfTransparency = true;
            _profile.CircleOfTransparencyType = type;
            _profile.CircleOfTransparencyRadius = radius;
            Settings.GlobalSettings.CotGradientMeshOutside = on;
            var world = new World(); world.CreatePlayer(1);
            int centre = ORIGIN + CHUNKS * 4;
            world.Player.X = (ushort)centre; world.Player.Y = (ushort)centre; world.Player.Z = 0;
            Seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Height = 20, Flags = flags };
            var previousTiles = Chunk.StaticTileData;
            // a map holding the grid's chunks: the checker finds a piece's chunk through it (Map.PeekChunk)
            var map = new Map(world, 0, 8, 8);
            typeof(World).GetField("<Map>k__BackingField", Fields)!.SetValue(world, map);
            var slots = (Chunk[])typeof(Map).GetField("_terrainChunks", Fields)!.GetValue(map)!;

            try
            {
                Chunk.StaticTileData = Seam.Game.UO.FileManager.TileData.StaticData;

                for (int cx = 0; cx < CHUNKS; cx++)
                for (int cy = 0; cy < CHUNKS; cy++)
                {
                    var chunk = Chunk.Create(world, (ORIGIN >> 3) + cx, (ORIGIN >> 3) + cy);
                    chunk.Mesh.Statics.Count = 64;
                    // ChunkMesh.TryAddStaticLike builds every static quad at vertex alpha 1
                    for (int i = 0; i < 64; i++)
                    {
                        ref var v = ref chunk.Mesh.Statics.Vertices[i];
                        v.Hue0.Z = v.Hue1.Z = v.Hue2.Z = v.Hue3.Z = 1f;
                    }
                    Chunks.Add(chunk);
                    slots[((ORIGIN >> 3) + cx) * 8 + (ORIGIN >> 3) + cy] = chunk;

                    for (int t = 0; t < 64; t++)
                    {
                        var st = Static.Create(world, 1, 0, 0);
                        st.X = (ushort)(ORIGIN + cx * 8 + (t >> 3)); st.Y = (ushort)(ORIGIN + cy * 8 + (t & 7)); st.Z = 0;
                        st.UpdateScreenPosition();
                        chunk.AddGameObject(st, t >> 3, t & 7);
                        st.InChunkMesh = true;
                        st.MeshSpriteIndex = t;
                        st.AlphaHue = 0xFF;
                        Statics.Add(st);
                    }
                }
            }
            finally { Chunk.StaticTileData = previousTiles; }

            Set("_world", world);
            Set("_maxZ", 127);
            Set("_maxGroundZ", (sbyte)127);
            Set("_minPixel", new Vector2(-4000, -4000));
            Set("_maxPixel", new Vector2(4000, 4000));
            Set("_alphaChanged", false);
            Set("_meshHueEpoch", new MeshHueEpoch());
            Set("_renderLists", _lists);
            // the production derivation of the frame's CoT inputs (Legacy: no _gpuWorld)
            typeof(GameScene).GetMethod("BeginCotFrame", Fields)!.Invoke(Scene, null);
            Assert.Equal(type == 1, (bool)typeof(GameScene).GetField("_cotGradientMode", Fields)!.GetValue(Scene)!);
            Assert.Equal(on && type == 1, (bool)typeof(GameScene).GetField("_cotMeshOutside", Fields)!.GetValue(Scene)!);
            typeof(GameScene).GetMethod("BeginMeshHueFrame", Fields)!.Invoke(Scene, null);
            _walk = typeof(GameScene).GetMethod("AddTileToRenderListCore", Fields)!.MakeGenericMethod(typeof(NormalTraversal))
                .CreateDelegate<Walk>();
            MoveCentre(0);
        }

        // A step: the camera follows the player by one tile, so the walls move under the circle, which stays where the
        // player is drawn (the screen centre, here the origin).
        public void MoveCentre(int tiles)
        {
            // the player's tile (P + tiles, P) lands on screen (0, 0); the centre (0, -44) puts it at distance 0
            int p = ORIGIN + CHUNKS * 4;
            _offset = new Point(tiles * 22 - 22, (2 * p + tiles) * 22 - 22);
            Set("_offset", _offset);
            Set("_screenPositionGen", (int)_frame);

            foreach (var st in Statics)
            {
                st.UpdateRealScreenPosition(_offset.X, _offset.Y);
                st.ScreenPositionGen = (int)_frame;
            }

            Set("_cotPlayerScreenPos", new Vector2(0, -44));
        }

        public (int transparent, int meshed) Frame()
        {
            Set("_drawFrame", ++_frame);
            _lists.Clear();

            foreach (var chunk in Chunks)
            {
                chunk.Mesh.Statics.ResetVisibility();
                chunk.Mesh.Statics.ResetAlpha();
            }

            for (int c = 0; c < Chunks.Count; c++)
            for (int t = 0; t < 64; t++)
            {
                _walk(Scene, Statics[c * 64 + t], false, 150, Chunks[c], false, false, false, false);
            }

            // as the fill does after its chunk loop (MeshLayer.CommitAlpha)
            foreach (var chunk in Chunks)
            {
                chunk.Mesh.Statics.CommitAlpha();
            }
#if MUOC_DEVTOOLS
            GameScene.CotMeshOutsideCheck.EndFill(Scene);
#endif

            int meshed = 0;

            foreach (var chunk in Chunks)
            {
                chunk.Mesh.Statics.BuildVisibleIndices();
                meshed += chunk.Mesh.Statics.VisibleSpriteCount;
            }

            return (((List<GameObject>)_transparent.GetValue(_lists)!).Count, meshed);
        }

        // the walk only (no counting), for the allocation check
        public void WalkOnly()
        {
            _lists.Clear();

            for (int c = 0; c < Chunks.Count; c++)
            for (int t = 0; t < 64; t++)
            {
                _walk(Scene, Statics[c * 64 + t], false, 150, Chunks[c], false, false, false, false);
            }
        }

        public List<GameObject> Transparent => (List<GameObject>)_transparent.GetValue(_lists)!;

        public int ChunkOf(Static st) => Statics.IndexOf(st) / 64;

        // one piece's tile walk, as the frame does it, returning the walk's pick tests for it
        public int PickTests(Static st)
        {
            var tests = typeof(GameScene).GetField("_walkPickTests", BindingFlags.Static | BindingFlags.NonPublic)!;
            Set("_drawFrame", ++_frame);
            _lists.Clear();
            Chunks[ChunkOf(st)].Mesh.Statics.ResetVisibility();
            int before = (int)tests.GetValue(null)!;
            _walk(Scene, st, false, 150, Chunks[ChunkOf(st)], false, false, false, false);
            return (int)tests.GetValue(null)! - before;
        }

        // a piece outside every tested radius
        public Static Outer => Statics.Find(s => s.RealScreenPosition.X == 0 && s.RealScreenPosition.Y == 7 * 44)!;

        public ulong VisibleMask(int chunk) => ((ulong[])typeof(MeshLayer).GetField("_visBits", Fields)!
            .GetValue(Chunks[chunk].Mesh.Statics)!)[0];

        public int Inside()
        {
            int n = 0;
            float r2 = _profile.CircleOfTransparencyRadius * _profile.CircleOfTransparencyRadius;

            foreach (var st in Statics)
            {
                float dx = st.RealScreenPosition.X, dy = st.RealScreenPosition.Y;
                n += dx * dx + dy * dy < r2 ? 1 : 0;
            }

            return n;
        }

        // the vertex bytes the frame's FlushAlphaChanges would upload, over all chunks
        public int TakeAlphaUploads()
        {
            int bytes = 0;

            foreach (var chunk in Chunks)
            {
                bytes += chunk.Mesh.Statics.TakeAlphaUploadForTests();
            }

            return bytes;
        }

        public void Set(string name, object value) => typeof(GameScene).GetField(name, Fields)!.SetValue(Scene, value);

        public void Dispose()
        {
            (_profile.UseCircleOfTransparency, _profile.CircleOfTransparencyType, _profile.CircleOfTransparencyRadius) = _previous;
            Settings.GlobalSettings.CotGradientMeshOutside = _previousSwitch;
            Seam.Dispose();
        }
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(200)]
    public void OutsidePiecesLeaveTheTransparentListOnlyWithTheSwitch(int radius)
    {
        (int transparent, int meshed) off, on;
        int total, inside;

        using (var grid = new Grid(radius, false))
        {
            off = grid.Frame();
            total = grid.Statics.Count;
            inside = grid.Inside();
        }

        using (var grid = new Grid(radius, true))
        {
            on = grid.Frame();
        }

        _out.WriteLine($"radius {radius}: walls {total}, inside {inside}; off: transparent {off.transparent} meshed {off.meshed}; " +
                       $"on: transparent {on.transparent} meshed {on.meshed}");

        // switch off: every CoT-eligible wall is a transparent-list entry whatever the radius (alpha 0 at the very centre is dropped)
        Assert.Equal(0, off.meshed);
        Assert.InRange(off.transparent, total - 8, total);
        // switch on: the outside walls are mesh sprites; together they cover the same walls
        Assert.Equal(total - inside, on.meshed);
        Assert.Equal(off.transparent, on.transparent + on.meshed);
        Assert.True(on.transparent < off.transparent);
    }

    // cot_gradient_shader on Compatibility: a piece that reaches into the circle with any pixel is on the transparent list at
    // full alpha (the shader fades its pixels), the rest stays in the mesh. By the piece's point alone a tall wall below the
    // circle would be cut off at its tile.
    [Theory]
    [InlineData(50, true)]
    [InlineData(100, true)]
    [InlineData(200, true)]
    [InlineData(100, false)]
    public void TheShadersCircleTakesEveryPieceThatReachesIntoIt(int radius, bool meshOutside)
    {
        using var grid = new Grid(radius, meshOutside);
        grid.Set("<ShaderGradientActive>k__BackingField", true);
        var offset = (Point)typeof(GameScene).GetField("_offset", Fields)!.GetValue(grid.Scene)!;
        var expected = new HashSet<GameObject>();

        for (int i = 0; i < grid.Statics.Count; i++)
        {
            Static st = grid.Statics[i];
            ref var v = ref grid.Chunks[i / 64].Mesh.Statics.Vertices[st.MeshSpriteIndex];
            int left = st.RealScreenPosition.X - 22, top = st.RealScreenPosition.Y - 100, right = left + 44, bottom = top + 144;
            v.Position0 = new Vector3(left + offset.X, top + offset.Y, 0);
            v.Position1 = new Vector3(right + offset.X, top + offset.Y, 0);
            v.Position2 = new Vector3(left + offset.X, bottom + offset.Y, 0);
            v.Position3 = new Vector3(right + offset.X, bottom + offset.Y, 0);

            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                float dx = x + 0.5f, dy = y + 0.5f + 44;
                if (dx * dx + dy * dy < radius * radius) expected.Add(st);
            }
        }

        (int transparent, int meshed) = grid.Frame();
        Assert.Equal(grid.Statics.Count, transparent + meshed);
        Assert.All(grid.Statics, st => Assert.Equal(255, st.AlphaHue));
        Assert.All(expected, st => Assert.Contains(st, grid.Transparent));

        if (meshOutside)
        {
            Assert.InRange(transparent, expected.Count, expected.Count + 12); // the margin of one pixel
            Assert.True(transparent > grid.Inside());
        }
        else
        {
            Assert.Equal(0, meshed);
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.5f)]
    [InlineData(2f)]
    public void TheBatchersCircleIsWhereTheGpuRendererPutsIt(float scale)
    {
        Matrix matrix = Matrix.CreateTranslation(-400, -300, 0) * Matrix.CreateScale(scale, scale, 1) * Matrix.CreateTranslation(420, 310, 0);
        float radius = GameScene.GradientCircle(new Vector2(410, 290), 150, in matrix, 800, 600, out Vector2 centre);
        Assert.Equal(-150 * scale, radius, 3);
        Vector2 target = Vector2.Transform(new Vector2(410, 290), matrix);
        Assert.Equal(target.X, 400 + centre.X, 3);
        Assert.Equal(target.Y, 300 - centre.Y, 3);
    }

    [Fact]
    public void SwitchOffKeepsGradientAlphaAndTransparentRouting()
    {
        using var grid = new Grid(100, false);
        grid.Frame();

        foreach (var st in grid.Statics)
        {
            float dx = st.RealScreenPosition.X, dy = st.RealScreenPosition.Y;
            byte expected = Uo.Render.CotGradient.Alpha(dx, dy, 0, 0, 100, true);
            Assert.Equal(expected, st.AlphaHue);
        }
    }

    [Fact]
    public void StepFlipsOnlyPiecesAtTheCircleEdge()
    {
        int flipsOn = Flips(true), flipsOff = Flips(false);
        _out.WriteLine($"radius 200, one-tile step: mesh visibility flips off {flipsOff}, on {flipsOn}");
        Assert.Equal(0, flipsOff);
        Assert.InRange(flipsOn, 1, 200);

        static int Flips(bool on)
        {
            using var grid = new Grid(200, on);
            grid.Frame();
            var before = new ulong[grid.Chunks.Count];
            for (int c = 0; c < before.Length; c++) before[c] = grid.VisibleMask(c);
            grid.MoveCentre(1);
            grid.Frame();
            int flips = 0;
            for (int c = 0; c < before.Length; c++) flips += System.Numerics.BitOperations.PopCount(before[c] ^ grid.VisibleMask(c));
            return flips;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalkDoesNotAllocate(bool on)
    {
        using var grid = new Grid(200, on);
        grid.Frame();
        AllocationAssert.Zero(grid.WalkOnly, attempts: 20);
    }

#if MUOC_DEVTOOLS
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckerAgreesWithTheProductionRouting(bool on)
    {
        var lines = new List<string>();
        bool previous = GameScene.CotMeshOutsideCheck.On;
        GameScene.CotMeshOutsideCheck.Reset();
        GameScene.CotMeshOutsideCheck.Sink = lines.Add;
        GameScene.CotMeshOutsideCheck.On = true;

        try
        {
            using var grid = new Grid(150, on);
            grid.Frame();
            grid.MoveCentre(1);
            grid.Frame();
            Assert.True(GameScene.CotMeshOutsideCheck.Mismatches == 0, lines.Count > 0 ? lines[0] : "");
            Assert.True(GameScene.CotMeshOutsideCheck.Routes > 0);
            Assert.True(GameScene.CotMeshOutsideCheck.Outside > 0);
            Assert.Empty(lines);

            Assert.Equal(on ? GameScene.CotMeshOutsideCheck.Outside - GameScene.CotMeshOutsideCheck.Culled : 0, GameScene.CotMeshOutsideCheck.Kept);
            // the grid has one wall per tile: no equal-depth neighbours drawn this frame
            Assert.Equal(0, GameScene.CotMeshOutsideCheck.TieNeighbours);

            // an inside wall kept on the mesh (an observable result the old path never produced) is a mismatch
            var inner = grid.Statics.Find(s => s.RealScreenPosition.X == 0 && s.RealScreenPosition.Y == 0)!;
            var layer = grid.Chunks[grid.ChunkOf(inner)].Mesh.Statics;
            GameScene.CotMeshOutsideCheck.Route(grid.Scene, inner);
            layer.SetVisible(inner.MeshSpriteIndex, 0xFF);
            GameScene.CotMeshOutsideCheck.EndFill(grid.Scene);
            Assert.Equal(1, GameScene.CotMeshOutsideCheck.Mismatches);
            Assert.Single(lines);
            Assert.Contains($"switch {on}", lines[0]);
        }
        finally
        {
            GameScene.CotMeshOutsideCheck.On = previous;
            GameScene.CotMeshOutsideCheck.Sink = null;
            GameScene.CotMeshOutsideCheck.Reset();
        }
    }
#endif

#if MUOC_DEVTOOLS
    [Fact]
    public void CheckerCountsEqualDepthNeighboursOfKeptPieces()
    {
        var lines = new List<string>();
        bool previous = GameScene.CotMeshOutsideCheck.On;
        GameScene.CotMeshOutsideCheck.Reset();
        GameScene.CotMeshOutsideCheck.Sink = lines.Add;
        GameScene.CotMeshOutsideCheck.On = true;

        try
        {
            using var grid = new Grid(100, true);
            var outer = grid.Outer;
            grid.Frame();
            GameScene.CotMeshOutsideCheck.Reset();
            // a second wall on the kept wall's tile at the same Z, drawn this frame from the CPU list: the same depth key
            var world = (World)typeof(GameScene).GetField("_world", Fields)!.GetValue(grid.Scene)!;
            var twin = Static.Create(world, 1, 0, 0);
            twin.X = outer.X; twin.Y = outer.Y; twin.Z = outer.Z;
            var previousTiles = Chunk.StaticTileData;
            try
            {
                Chunk.StaticTileData = grid.Seam.Game.UO.FileManager.TileData.StaticData;
                grid.Chunks[grid.ChunkOf(outer)].AddGameObject(twin, outer.X & 7, outer.Y & 7);
            }
            finally { Chunk.StaticTileData = previousTiles; }
            twin.DrawnFrame = (uint)typeof(GameScene).GetField("_drawFrame", Fields)!.GetValue(grid.Scene)!;
            GameScene.CotMeshOutsideCheck.Route(grid.Scene, outer);
            GameScene.CotMeshOutsideCheck.EndFill(grid.Scene);
            Assert.Equal(0, GameScene.CotMeshOutsideCheck.Mismatches);
            Assert.Equal(1, GameScene.CotMeshOutsideCheck.TieNeighbours);
            Assert.Equal(1, GameScene.CotMeshOutsideCheck.TieOther);
            Assert.Contains(lines, l => l.Contains("tie risk"));
        }
        finally
        {
            GameScene.CotMeshOutsideCheck.On = previous;
            GameScene.CotMeshOutsideCheck.Sink = null;
            GameScene.CotMeshOutsideCheck.Reset();
        }
    }
#endif

    // tiledata Translucent walls: CalculateAlpha steps them toward 178, then Gradient sets 255 outside the circle; the old path
    // queued them at 255, the switch draws them from the mesh at vertex alpha 1
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TranslucentOutsidePiecesDrawOpaqueInBothStates(bool on)
    {
        var step = typeof(GameScene).GetField("_alphaStepSize", BindingFlags.Static | BindingFlags.NonPublic)!;
        var snap = typeof(GameScene).GetField("_snapAlphas", BindingFlags.Static | BindingFlags.NonPublic)!;
        object oldStep = step.GetValue(null)!, oldSnap = snap.GetValue(null)!;

        try
        {
            step.SetValue(null, 25); snap.SetValue(null, false);
            using var grid = new Grid(100, on, TileFlag.Translucent);
            grid.Set("_alphaChanged", true);
            grid.Frame();
            var outer = grid.Outer;
            var layer = grid.Chunks[grid.ChunkOf(outer)].Mesh.Statics;
            Assert.Equal(0xFF, outer.AlphaHue);
            Assert.Equal(on, layer.IsVisible(outer.MeshSpriteIndex));
            Assert.Equal(!on, grid.Transparent.Contains(outer));
            Assert.Equal(1f, layer.Vertices[outer.MeshSpriteIndex].Hue0.Z);
        }
        finally { step.SetValue(null, oldStep); snap.SetValue(null, oldSnap); }
    }

    // Picking of an outside piece: the transparent list's gate (Z at most the max ground Z, mouse outside the circle) holds
    // in both switch states.
    [Theory]
    [InlineData(false, true, false, 1)]
    [InlineData(true, true, false, 1)]
    [InlineData(false, false, false, 0)]
    [InlineData(true, false, false, 0)]
    [InlineData(false, true, true, 0)]
    [InlineData(true, true, true, 0)]
    public void OutsidePiecePickingKeepsTheOldGate(bool on, bool underGroundZ, bool mouseInCircle, int expected)
    {
        var pickSkip = typeof(GameScene).Assembly.GetType("MUOC.Game.Scenes.PickSkip")!.GetField("Off")!;
        object oldSkip = pickSkip.GetValue(null)!;
        var oldMouse = SelectedObject.TranslatedMousePositionByViewport;

        try
        {
            pickSkip.SetValue(null, false);
            using var grid = new Grid(100, on);
            grid.Set("_maxGroundZ", underGroundZ ? (sbyte)127 : (sbyte)-1);
            SelectedObject.TranslatedMousePositionByViewport = mouseInCircle ? new Point(0, -44) : new Point(3000, 3000);
            Assert.Equal(expected, grid.PickTests(grid.Outer));
        }
        finally
        {
            pickSkip.SetValue(null, oldSkip);
            SelectedObject.TranslatedMousePositionByViewport = oldMouse;
        }
    }

    // The frame's derivation: only Legacy (no _gpuWorld) with Gradient CoT and the setting on keeps outside pieces on the mesh.
    [Theory]
    [InlineData(true, 1, false, true, true)]
    [InlineData(true, 1, true, true, false)]
    [InlineData(true, 1, false, false, false)]
    [InlineData(true, 0, false, true, false)]
    [InlineData(false, 1, false, true, false)]
    public void FrameFlagFollowsRendererModeAndSetting(bool circle, int type, bool gpu, bool setting, bool expected)
    {
        using var seam = new Network.Packets.GameSeam();
        var profile = ProfileManager.CurrentProfile;
        var old = (profile.UseCircleOfTransparency, profile.CircleOfTransparencyType);
        bool previous = Settings.GlobalSettings.CotGradientMeshOutside;

        try
        {
            profile.UseCircleOfTransparency = circle;
            profile.CircleOfTransparencyType = type;
            Settings.GlobalSettings.CotGradientMeshOutside = setting;
            var world = new World(); world.CreatePlayer(1);
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            typeof(GameScene).GetField("_world", Fields)!.SetValue(scene, world);
            if (gpu) typeof(GameScene).GetField("_gpuWorld", Fields)!.SetValue(scene, RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer)));
            typeof(GameScene).GetMethod("BeginCotFrame", Fields)!.Invoke(scene, null);
            Assert.Equal(expected, (bool)typeof(GameScene).GetField("_cotMeshOutside", Fields)!.GetValue(scene)!);
        }
        finally
        {
            (profile.UseCircleOfTransparency, profile.CircleOfTransparencyType) = old;
            Settings.GlobalSettings.CotGradientMeshOutside = previous;
        }
    }

    // Suspect 1 (Gpu): CPU Gradient turns the baked-object skip off (a full walk every frame); cot_gradient_shader keeps it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuGradientSkipFollowsTheShaderSwitch(bool shader)
    {
        using var seam = new Network.Packets.GameSeam();
        bool previous = Settings.GlobalSettings.CotGradientShader;
        var profile = ProfileManager.CurrentProfile;
        var old = (profile.UseCircleOfTransparency, profile.CircleOfTransparencyType);

        try
        {
            Settings.GlobalSettings.CotGradientShader = shader;
            profile.UseCircleOfTransparency = true;
            profile.CircleOfTransparencyType = 1;
            var world = new World(); world.CreatePlayer(1);
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            var camera = new Camera(.5f, 2.5f) { Bounds = new Rectangle(0, 0, 1280, 720), Zoom = 1 };
            typeof(Scene).GetField("<Camera>k__BackingField", Fields)!.SetValue(scene, camera);
            Set("_world", world);
            Set("_gpuWorld", RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer)));
            Set("_maxZ", 127);
            typeof(GameScene).GetMethod("BeginCotGradient", Fields)!.Invoke(scene, null);
            typeof(GameScene).GetMethod("GpuPrepareBegin", Fields)!.Invoke(scene, null);
            Assert.Equal(shader, (bool)typeof(GameScene).GetField("_gpuSkipEnabled", Fields)!.GetValue(scene)!);
            void Set(string name, object value) => typeof(GameScene).GetField(name, Fields)!.SetValue(scene, value);
        }
        finally
        {
            Settings.GlobalSettings.CotGradientShader = previous;
            (profile.UseCircleOfTransparency, profile.CircleOfTransparencyType) = old;
        }
    }

    // Full CoT (type 0) flags every eligible meshed static with the circle alpha each frame; the shader applies the circle
    // around the player, so the flags depend on the player's Z, not on where the circle is. A standing or walking player
    // re-uploads nothing after the first frame; a Z change re-uploads once.
    [Fact]
    public void FullCotUploadsAlphaOnlyWhenFlagsChange()
    {
        using var grid = new Grid(100, false, type: 0);
        var world = (World)typeof(GameScene).GetField("_world", Fields)!.GetValue(grid.Scene)!;
        int full = 0;

        foreach (var chunk in grid.Chunks)
        {
            full += chunk.Mesh.Statics.Count * UltimaBatcher2D.PositionNormalTextureColor4.SIZE_IN_BYTES;
        }

        grid.Frame();
        int first = grid.TakeAlphaUploads();
        Assert.Equal(full, first);
        var flagged = grid.Chunks[0].Mesh.Statics.Vertices[0].Hue0.Z;
        Assert.True(flagged > 1f);

        int standing = 0, walking = 0;

        for (int i = 0; i < 5; i++)
        {
            grid.Frame();
            standing += grid.TakeAlphaUploads();
        }

        for (int step = 1; step <= 5; step++)
        {
            grid.MoveCentre(step);
            grid.Frame();
            walking += grid.TakeAlphaUploads();
        }

        _out.WriteLine($"alpha upload bytes: first {first}, standing 5 frames {standing}, walking 5 steps {walking}");
        Assert.Equal(0, standing);
        Assert.Equal(0, walking);

        // above the walls: no piece is eligible, every flag goes back to 1 once
        world.Player.Z = 60;
        grid.Frame();
        Assert.Equal(full, grid.TakeAlphaUploads());
        Assert.Equal(1f, grid.Chunks[0].Mesh.Statics.Vertices[0].Hue0.Z);
        grid.Frame();
        Assert.Equal(0, grid.TakeAlphaUploads());
    }
}
