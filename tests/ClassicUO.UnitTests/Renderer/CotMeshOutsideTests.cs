using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Renderer;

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
        private const int CHUNKS = 5, ORIGIN = 800;
        private readonly Network.Packets.GameSeam _seam = new();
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

        public Grid(int radius, bool on)
        {
            _previous = (_profile.UseCircleOfTransparency, _profile.CircleOfTransparencyType, _profile.CircleOfTransparencyRadius);
            _profile.UseCircleOfTransparency = true;
            _profile.CircleOfTransparencyType = 1;
            _profile.CircleOfTransparencyRadius = radius;
            Settings.GlobalSettings.CotGradientMeshOutside = on;
            var world = new World(); world.CreatePlayer(1);
            int centre = ORIGIN + CHUNKS * 4;
            world.Player.X = (ushort)centre; world.Player.Y = (ushort)centre; world.Player.Z = 0;
            _seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Height = 20 };
            var previousTiles = Chunk.StaticTileData;

            try
            {
                Chunk.StaticTileData = _seam.Game.UO.FileManager.TileData.StaticData;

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
            Set("_cotGradientMode", true);
            Set("_cotRadiusSq", (float)(radius * radius));
            Set("_cotMeshOutside", on);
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

        public void Set(string name, object value) => typeof(GameScene).GetField(name, Fields)!.SetValue(Scene, value);

        public void Dispose()
        {
            (_profile.UseCircleOfTransparency, _profile.CircleOfTransparencyType, _profile.CircleOfTransparencyRadius) = _previous;
            Settings.GlobalSettings.CotGradientMeshOutside = _previousSwitch;
            _seam.Dispose();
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

#if CUO_DEVTOOLS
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
            Assert.Equal(on ? GameScene.CotMeshOutsideCheck.Outside : 0, GameScene.CotMeshOutsideCheck.Moved);
            Assert.Empty(lines);

            // a wall inside the circle reported as kept on the mesh, and a kept wall left translucent, are both mismatches
            var inner = grid.Statics.Find(s => s.RealScreenPosition.X == 0 && s.RealScreenPosition.Y == 44)
                        ?? grid.Statics.Find(s => Math.Abs(s.RealScreenPosition.X) < 50 && Math.Abs(s.RealScreenPosition.Y) < 50)!;
            GameScene.CotMeshOutsideCheck.Route(grid.Scene, inner, 0xFF, true);
            inner.AlphaHue = 0xFF;
            grid.Chunks[0].Mesh.Statics.Vertices[inner.MeshSpriteIndex].Hue0.Z = 1.5f;
            GameScene.CotMeshOutsideCheck.Meshed(grid.Scene, inner, grid.Chunks[0].Mesh.Statics, true);
            Assert.Equal(2, GameScene.CotMeshOutsideCheck.Mismatches);
            Assert.Equal(2, lines.Count);
            Assert.All(lines, l => Assert.Contains($"switch {on}", l));
        }
        finally
        {
            GameScene.CotMeshOutsideCheck.On = previous;
            GameScene.CotMeshOutsideCheck.Sink = null;
            GameScene.CotMeshOutsideCheck.Reset();
        }
    }
#endif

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
}
