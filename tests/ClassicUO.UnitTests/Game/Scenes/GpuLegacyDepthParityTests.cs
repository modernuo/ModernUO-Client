// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.Map;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game.Scenes;

// Key-mode contract, P2/P3/P6. Only asset residency is synthetic: Select and both resolvers are production code.
// The fragment probe below transcribes the key shaders and pass state, without requiring a graphics device.
[Collection(nameof(DepthModelSwitchCollection))]
public sealed class GpuLegacyDepthParityTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly bool? _previous = DepthModel.OverrideForTests;
    private readonly ArtLoader _arts;
    private readonly AnimationsLoader _anims;
    private readonly GpuSpriteTables _tables;
    private readonly DynamicSpriteTests.FakeAtlas _atlas;

    public GpuLegacyDepthParityTests(ITestOutputHelper output)
    {
        _output = output;
        DepthModel.OverrideForTests = false;
        (_arts, var art) = DynamicSpriteTests.ArtFixture();
        (_anims, var anim) = DynamicSpriteTests.AnimFixture(5);
        // Deliberately broad, untrimmed opaque coverage: adjacent anchors and both mounted strips overlap the effect.
        art.Sprites[0x4000 + 0x0E75] = new SpriteEntry
        {
            Page = 3, W = 132, H = 600, OrigW = 132, OrigH = 600
        };
        for (int i = 0; i < anim.AnimFrames.Length; i++)
        {
            anim.AnimFrames[i].Sprite = new SpriteEntry { Page = 0, W = 88, H = 352, OrigW = 88, OrigH = 352 };
            anim.AnimFrames[i].CenterX = 44;
            anim.AnimFrames[i].CenterY = -176;
        }
        _tables = new GpuSpriteTables(art.Sprites, anim.AnimFrames, null, 3000, 40, false);
        _atlas = new DynamicSpriteTests.FakeAtlas(_anims, art.Sprites);
        Assert.Equal(CompareFunction.LessEqual, DepthStencilState.Default.DepthBufferFunction);
        Assert.True(DepthStencilState.Default.DepthBufferWriteEnable);
    }

    public void Dispose() => DepthModel.OverrideForTests = _previous;

    private sealed record Resolved(string Name, LegacyDraw Legacy, SpriteInstance Gpu, int GpuOrdinal = 0, int LegacyOrdinal = 0);

    // View.CalculateDepthZ at rest. Inputs are tile/priority, never renderer keys; the extracts add their own offsets.
    private static float Depth(int x, int y, int priority) => x + y + (127 + priority) * .01f;
    private static int ScreenX(int x, int y) => (x - y) * 22 - 22;
    private static int ScreenY(int x, int y) => (x + y) * 22 - 22;

    private Resolved Item(string name, int x, int y, int priority = 0, ushort hue = 0)
    {
        ItemSpriteInput input = DynamicSpriteTests.ItemCase("plain");
        input.X = (ushort)x;
        input.Y = (ushort)y;
        input.Z = (sbyte)priority;
        input.Hue = hue;
        var extract = new ItemSpriteExtract(_arts, _anims);
        Assert.True(extract.Select(in input, true, ScreenX(x, y), ScreenY(x, y) - priority * 4, Depth(x, y, priority)));
        Assert.Single(extract.Selected.ToArray());
        return Resolve(name, extract.Selected[0]);
    }

    private Resolved Effect(string name, int x, int y, int priority = 2)
    {
        var input = new EffectSpriteInput
        {
            Kind = EffectState.KIND_FIXED, Graphic = 0x0E75, AnimGraphic = 0x0E75,
            X = (ushort)x, Drawable = true, Blend = GraphicEffectBlendMode.ScreenMore
        };
        var extract = new EffectSpriteExtract(_arts);
        Assert.True(extract.Select(in input, ScreenX(x, y), ScreenY(x, y) - (priority - 2) * 4, Depth(x, y, priority)));
        Assert.True(extract.HasSprite);
        Assert.True(LegacySpriteResolve.ResolveEffect(_atlas, in extract.Sprite, out var legacy));
        var buffer = new SpriteInstance[1];
        int count = 0;
        GpuEffectResolve.Resolve(in _tables, in extract.Sprite, 0, 0, ref buffer, ref count);
        Assert.Equal(1, count);
        Assert.True(buffer[0].Translucent);
        return new Resolved(name, legacy, buffer[0]);
    }

    private Resolved Resolve(string name, in DynamicSprite sprite)
    {
        Assert.False(sprite.Geo);
        Assert.True(LegacySpriteResolve.Resolve(_atlas, in sprite, out var legacy));
        var buffer = new SpriteInstance[1];
        int count = 0;
        GpuSpriteResolve.Resolve(in _tables, in sprite, 0, 0, ref buffer, ref count);
        Assert.Equal(1, count);
        return new Resolved(name, legacy, buffer[0]);
    }

    private Resolved[] Mobile(int x, int y, bool mounted)
    {
        var mirror = new WorldMirror();
        var entity = DynamicSpriteTests.MobileCase(mirror, mounted ? "mounted" : "plain");
        mirror.UpsertMobile(0x100, 400, 0, (ushort)x, (ushort)y, 0, 2, 0, false);
        var extract = new MobileSpriteExtract(_anims);
        extract.Begin(in _tables, 0, 0);
        extract.Select(entity, ScreenX(x, y), ScreenY(x, y), Depth(x, y, 1));
        return extract.Selected.ToArray().Where(s => (int)s.Hue.Y != ClassicUO.Renderer.ShaderHueTranslator.SHADER_SHADOW)
            .Select((s, i) => Resolve($"{(mounted ? "mounted" : "mobile")}/{s.Body}/strip{i}", in s)).ToArray();
    }

    private static Rectangle LegacyRect(Resolved r) => new((int)r.Legacy.Position.X, (int)r.Legacy.Position.Y,
        r.Legacy.Source.Width, r.Legacy.Source.Height);
    private static Rectangle GpuRect(Resolved r) => new(r.Gpu.X, r.Gpu.Y, r.Gpu.Width, r.Gpu.Height);

    private static Rectangle SharedCoverage(Resolved a, Resolved b) =>
        Rectangle.Intersect(Rectangle.Intersect(LegacyRect(a), LegacyRect(b)),
            Rectangle.Intersect(GpuRect(a), GpuRect(b)));

    private static void RequireOverlap(Resolved a, Resolved b)
    {
        Rectangle overlap = SharedCoverage(a, b);
        Assert.True(overlap.Width > 0 && overlap.Height > 0,
            $"no shared covered pixel: {a.Name} Legacy {LegacyRect(a)} GPU {GpuRect(a)}, {b.Name} Legacy {LegacyRect(b)} GPU {GpuRect(b)}");
    }

    private static float LegacyWindow(Resolved r)
    {
        // Batcher2D.ApplyStates' actual off-centre projection, short.MinValue .. short.MaxValue.
        var matrix = Matrix.CreateOrthographicOffCenter(0, 800, 600, 0, short.MinValue, short.MaxValue);
        return Vector3.Transform(new Vector3(0, 0, r.Legacy.Depth), matrix).Z;
    }

    private static float GpuWindow(Resolved r, float cameraSum)
    {
        // sprite.hlsl VSMain, key mode: signed camera-relative key, then saturate.
        int relative = unchecked((int)(r.Gpu.Depth - BakeJob.CameraDepthKey(cameraSum)));
        return Math.Clamp(.5f - relative * Uo.Render.Renderer.DepthScale, 0f, 1f);
    }

    private static bool GpuAccepts(float depth, float stored, bool translucent, bool effect)
    {
        bool inclusive = (bool)typeof(Uo.Render.Renderer)
            .GetMethod("UsesInclusiveDepth", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { translucent, effect })!;
        return inclusive ? depth <= stored : depth < stored;
    }

    private void Trace(Resolved r, float cameraSum) => _output.WriteLine(
        $"{r.Name}: Legacy={r.Legacy.Depth:R}, window={LegacyWindow(r):R}; GPU key={r.Gpu.Depth}, window={GpuWindow(r, cameraSum):R}");

    // Opaque dynamic capture reverses submissions; baked instances stay forward (ChunkStore.StageUploads).
    private string OpaqueWinner(Resolved a, Resolved b, bool gpu, float cameraSum, bool baked = false)
    {
        RequireOverlap(a, b);
        string winner = "clear";
        float stored = 1f;
        IEnumerable<Resolved> draws = gpu && !baked ? new[] { b, a } : new[] { a, b };
        if (baked) draws = draws.OrderBy(r => gpu ? r.GpuOrdinal : r.LegacyOrdinal);
        foreach (var r in draws)
        {
            float z = gpu ? GpuWindow(r, cameraSum) : LegacyWindow(r);
            if (gpu ? GpuAccepts(z, stored, false, false) : z <= stored)
            {
                winner = r.Name;
                stored = z;
            }
        }
        return winner;
    }

    private void AssertOpaque(Resolved a, Resolved b, string expected, float cameraSum, bool baked = false)
    {
        Trace(a, cameraSum);
        Trace(b, cameraSum);
        Assert.Equal(expected, OpaqueWinner(a, b, false, cameraSum, baked));
        Assert.Equal(expected, OpaqueWinner(a, b, true, cameraSum, baked));
    }

    private void AssertEffectAcceptance(Resolved opaque, Resolved effect, bool expected, float cameraSum = 200)
    {
        RequireOverlap(opaque, effect);
        Trace(opaque, cameraSum);
        Trace(effect, cameraSum);
        Assert.Equal(expected, LegacyWindow(effect) <= LegacyWindow(opaque));
        Assert.Equal(expected, GpuAccepts(GpuWindow(effect, cameraSum), GpuWindow(opaque, cameraSum), true, true));
    }

    [Fact]
    public void SameRowItemsWithinChunkPreserveIncreasingXTies()
    {
        foreach (int x in new[] { 0, 1, 7, 14, 16, 30, 100 })
            AssertOpaque(Item("left", x, 200 - x), Item("right", x + 1, 199 - x), "right", 200);
    }

    [Fact(Skip = "fix 1 parked: full-X shared ordering needs wider keys and a depth precision solution; modulo-X reverses cross-tile ties")]
    public void SameRowItemsAcrossEveryColumnWrapPreserveIncreasingXTies()
    {
        var pairs = new[] { 15, 31, 47, 63, 95 }.Select(x =>
            (A: Item($"x{x}", x, 200 - x), B: Item($"x{x + 1}", x + 1, 199 - x))).ToArray();
        foreach (var p in pairs) { RequireOverlap(p.A, p.B); Trace(p.A, 200); Trace(p.B, 200); }
        Assert.All(pairs, p => Assert.Equal(p.B.Name, OpaqueWinner(p.A, p.B, false, 200)));
        Assert.All(pairs, p => Assert.Equal(p.B.Name, OpaqueWinner(p.A, p.B, true, 200)));
    }

    [Fact]
    public void LaterDynamicItemWinsEqualPrimaryBakedStaticTie()
    {
        AssertOpaque(BakeSameTileStatics()[0], Item("later item", 100, 100), "later item", 200);
    }

    [Fact(Skip = "fix 1 parked: full-X shared ordering needs wider keys and a depth precision solution; modulo-X reverses cross-tile ties")]
    public void LaterXDynamicItemWinsEqualPrimaryBakedRankSevenTie()
    {
        AssertOpaque(BakeSameTileStatics()[7], Item("later X item", 101, 99), "later X item", 200);
    }

    [Fact(Skip = "fix 1 parked: full-X shared ordering needs wider keys and a depth precision solution; modulo-X reverses cross-tile ties")]
    public void LaterXBakedStaticWinsEqualPrimaryDynamicItemTie()
    {
        AssertOpaque(Item("earlier X item", 99, 101), BakeSameTileStatics()[0], "rank0", 200);
    }

    [Fact]
    public void SameTileDynamicMobileRankSevenTiesKeepLastSubmission()
    {
        var strips = Mobile(100, 100, false);
        Assert.Equal(2, strips.Length);
        // Ten separately extracted mobiles at the same tile all have rank 7; reversal still preserves the last one.
        for (int i = 1; i < 10; i++)
            AssertOpaque(strips[0], Mobile(100, 100, false)[0] with { Name = $"later{i}" }, $"later{i}", 200);
    }

    [Fact]
    public void CameraRelativeDepthInsideClampPreservesPrimaryOrder()
    {
        foreach (float camera in new[] { 100f, 200f, 300f })
            AssertOpaque(Item("far", 100, 100), Item("near", 100, 100, 1), "near", camera);
    }

    [Fact]
    public void CameraRelativeDepthAtLargeFrontOffsetPreservesPrimaryOrder() =>
        AssertOpaque(Item("near", 100, 100, 2), Item("far", 100, 100, 1), "near", 0);

    [Fact]
    public void CameraRelativeDepthAtLargeBackOffsetStillDraws() =>
        AssertOpaque(Item("far", 100, 100), Item("near", 100, 100, 1), "near", 400);

    [Theory]
    [InlineData(-32767)]
    [InlineData(0)]
    [InlineData(32767)]
    public void WidenedDepthRangeKeepsEveryRankDistinct(int primaryOffset)
    {
        var sprite = Item("rank precision", 500, 500);
        float previous = 1f;
        for (int rank = 0; rank < 8; rank++)
        {
            var instance = sprite.Gpu;
            instance.Depth = BakeJob.DepthKeyD(100127 + primaryOffset, 0, rank);
            float window = GpuWindow(sprite with { Gpu = instance }, 1000);
            Assert.True(window > 0f && window < previous,
                $"primary offset {primaryOffset}, rank {rank}: {window:R} after {previous:R}");
            previous = window;
        }
    }

    [Fact]
    public void GroundEffectAndItemsOnSameAndAdjacentTilesAgree()
    {
        foreach (var (dx, dy, accepted) in new[] { (0, 0, true), (-1, 0, true), (1, 0, false), (0, -1, true), (0, 1, false) })
            AssertEffectAcceptance(Item("item", 100 + dx, 100 + dy), Effect("ground effect", 100, 100), accepted);
    }

    [Fact]
    public void GroundEffectAndMobileOnSameAndAdjacentTilesAgree()
    {
        foreach (var (dx, dy, accepted) in new[] { (0, 0, false), (-1, 0, true), (1, 0, false), (0, -1, true), (0, 1, false) })
        {
            var strips = Mobile(100 + dx, 100 + dy, false);
            Assert.Equal(2, strips.Length);
            AssertEffectAcceptance(strips[0], Effect("ground effect", 100, 100), accepted);
        }
    }

    [Fact]
    public void GroundEffectAndMountedStripsOnSameAndAdjacentTilesAgree()
    {
        foreach (var (dx, dy) in new[] { (0, 0), (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1) })
        {
            var strips = Mobile(100 + dx, 100 + dy, true);
            Assert.Equal(4, strips.Length);
            var effect = Effect("ground effect", 100, 100);
            int compared = 0;
            foreach (var strip in strips)
            {
                Rectangle overlap = SharedCoverage(strip, effect);
                if (overlap.Width <= 0 || overlap.Height <= 0) continue;
                // At (-1,-1), the upper strips are behind the effect and lower strips are in front (Legacy 200.28/202.28).
                bool upper = strip.Name.EndsWith("strip0") || strip.Name.EndsWith("strip2");
                bool accepted = dx + dy < 0 && upper;
                AssertEffectAcceptance(strip, effect, accepted);
                compared++;
            }
            Assert.True(compared >= 2, $"mounted at {dx},{dy}: {compared} overlapping strips");
            if (dx <= 0 && dy <= 0) Assert.Equal(4, compared);
        }
    }

    [Fact]
    public void EqualPrimaryGroundEffectAfterMobilePassesLegacyTie()
    {
        // Effect priority +2, mobile +1 then strip +1: priority 51 gives equal extracted depths 202.28.
        var mobile = Mobile(100, 100, false)[0];
        var effect = Effect("equal-primary effect", 100, 100, 51);
        Assert.Equal(mobile.Gpu.Depth, effect.Gpu.Depth);
        AssertEffectAcceptance(mobile, effect, true);
    }

    [Fact]
    public void EqualPrimaryGroundEffectAfterItemPassesLegacyTie()
    {
        AssertEffectAcceptance(Item("item", 100, 100, 2), Effect("equal-key effect", 100, 100), true);
    }

    [Fact]
    public void EqualKeyTranslucentEffectsKeepLegacySubmissionOrder()
    {
        var a = Effect("first", 100, 100);
        var b = Effect("second", 100, 100);
        AssertEffectStack(new[] { a, b }, new[] { "first", "second" });
    }

    [Fact]
    public void NearThenFarBlendedEffectsBothContribute()
    {
        AssertEffectStack(new[] { Effect("near", 100, 100, 3), Effect("far", 100, 100, 2) },
            new[] { "near", "far" }, new[] { "far", "near" });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectStageRestoresDefaultDepthOnNormalAndExceptionalExit(bool throws)
    {
        // Empty queues let the real SetStencil flush without a graphics device.
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        var stencil = typeof(UltimaBatcher2D).GetField("_stencil", BindingFlags.NonPublic | BindingFlags.Instance)!;
        typeof(UltimaBatcher2D).GetField("_geoMark", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, -1);
        stencil.SetValue(batcher, DepthStencilState.Default);
        var effects = new List<GameObject>();
        if (throws) effects.Add(null);
        var draw = typeof(RenderLists).GetMethod("DrawEffectRenderList", BindingFlags.NonPublic | BindingFlags.Static)!;
        var exception = Record.Exception(() => draw.Invoke(null, new object[] { batcher, effects, sbyte.MaxValue }));
        if (throws)
            Assert.IsType<NullReferenceException>(Assert.IsType<TargetInvocationException>(exception).InnerException);
        else
            Assert.Null(exception);
        Assert.Same(DepthStencilState.Default, stencil.GetValue(batcher));
    }

    private void AssertEffectStack(Resolved[] submissions, string[] expected, string[] gpuOrder = null)
    {
        RequireOverlap(submissions[0], submissions[1]);
        using var seam = EffectSeam();
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        DrawList("DrawEffectRenderList", batcher, submissions.Select(_ => TestEffect()).ToList<GameObject>());
        Assert.Equal(submissions.Length, capture.States.Count);
        var legacyAccepted = new List<string>();
        float stored = 1f;
        for (int i = 0; i < submissions.Length; i++)
        {
            var r = submissions[i];
            Trace(r, 200);
            if (LegacyWindow(r) <= stored)
            {
                legacyAccepted.Add(r.Name);
                if (capture.States[i].DepthBufferWriteEnable) stored = LegacyWindow(r);
            }
        }
        Assert.Equal(expected, legacyAccepted);
        // GpuWorldRenderer reverses capture; WorldRenderer sorts ascending depth/reverse instance index.
        var reversed = submissions.Reverse().ToArray();
        ulong[] keys = reversed.Select((r, i) => (ulong)r.Gpu.Depth << 32 | (uint.MaxValue - (uint)i)).ToArray();
        WorldRenderer.SortTransKeys(keys);
        var gpuAccepted = keys.Select(k => reversed[uint.MaxValue - (uint)k])
            .Where(r => GpuAccepts(GpuWindow(r, 200), 1f, true, true)).Select(r => r.Name).ToArray();
        Assert.Equal(gpuOrder ?? expected, gpuAccepted);
    }

    private GameSeam EffectSeam(bool profile = false)
    {
        var seam = new GameSeam(profile: profile);
        seam.Game.UO.FileManager.Arts.SetTablesForTests(_arts.PackSpriteEntries);
        seam.ResidentArt(0x0E75, 132, 600);
        seam.Resident(0x4E20, 40, 200);
        return seam;
    }

    private static GameEffect TestEffect(bool lightning = false, World world = null)
    {
        var effect = (GameEffect)RuntimeHelpers.GetUninitializedObject(lightning ? typeof(LightningEffect) : typeof(FixedEffect));
        typeof(BaseGameObject).GetField("<World>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(effect, world);
        effect.AllowedToDraw = true;
        var store = new Friflo.Engine.ECS.EntityStore();
        effect.EcsEntity = store.CreateEntity();
        effect.EcsEntity.AddComponent(new EffectState
        {
            Kind = lightning ? EffectState.KIND_LIGHTNING : EffectState.KIND_FIXED,
            Graphic = lightning ? (ushort)0x4E20 : (ushort)0x0E75,
            AnimGraphic = lightning ? (ushort)0x4E20 : (ushort)0x0E75
        });
        return effect;
    }

    private static readonly FieldInfo StencilField = typeof(UltimaBatcher2D).GetField("_stencil", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo QueueField = typeof(UltimaBatcher2D).GetField("_numSprites", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static UltimaBatcher2D TestBatcher()
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        typeof(UltimaBatcher2D).GetField("_started", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, true);
        typeof(UltimaBatcher2D).GetField("_geoMark", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, -1);
        typeof(UltimaBatcher2D).GetField("_vertexInfo", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(batcher, new UltimaBatcher2D.PositionNormalTextureColor4[UltimaBatcher2D.MAX_SPRITES]);
        typeof(UltimaBatcher2D).GetField("_textureInfo", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(batcher, new Texture2D[UltimaBatcher2D.MAX_SPRITES]);
        StencilField.SetValue(batcher, DepthStencilState.Default);
        return batcher;
    }

    private static void DrawList(string method, UltimaBatcher2D batcher, List<GameObject> list) =>
        typeof(RenderLists).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { batcher, list, sbyte.MaxValue });

    private sealed class DepthCapture(UltimaBatcher2D batcher) : ISpriteCapture
    {
        public readonly List<DepthStencilState> States = new();
        public readonly List<float> Depths = new();
        public readonly List<SpriteCaptureMode> Modes = new();
        public readonly List<Vector3> Hues = new();
        public bool QueueSprite;
        private bool Capture(float depth, SpriteCaptureMode mode, Vector3 hue)
        {
            States.Add((DepthStencilState)StencilField.GetValue(batcher)!);
            Depths.Add(depth);
            Modes.Add(mode);
            Hues.Add(hue);
            return !QueueSprite;
        }
        public bool Draw(Texture2D t, Vector2 p, Rectangle s, Vector3 h, bool f, bool scaled, float d, SpriteCaptureMode m)
            => Capture(d, m, h);
        public bool DrawRotated(Texture2D t, Vector2 p, Rectangle s, Vector3 h, float r, float d) => Capture(d, SpriteCaptureMode.Normal, h);
        public bool DrawSitted(Texture2D t, Vector2 p, Rectangle s, Vector3 mod, Vector3 h, bool f, float d) => Capture(d, SpriteCaptureMode.Normal, h);
    }

    private sealed class DepthMarker(DepthCapture capture) : GameObject(null)
    {
        public override bool CheckMouseSelection() => false;
        public override bool Draw(UltimaBatcher2D batcher, int x, int y, float depth) =>
            capture.Draw(null, default, default, default, false, false, depth, SpriteCaptureMode.Normal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void OpaqueLateListSpriteCannotOverwriteNearerNoWriteEffects(bool treeInFront, bool transparentEffects, bool straddlesTree)
    {
        using var seam = EffectSeam(profile: true);
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        // Foliage follows the same opaque-body + late-shadow path as the reported tree.
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        GameEffect EffectAt(int y)
        {
            var effect = TestEffect(world: world);
            effect.EcsEntity.GetComponent<EffectState>().Blend = (byte)GraphicEffectBlendMode.ScreenMore;
            effect.X = 1372;
            effect.Y = (ushort)y;
            effect.PriorityZ = 5;
            effect.AlphaHue = transparentEffects ? (byte)178 : byte.MaxValue;
            return effect;
        }
        var tree = new Static(world) { Graphic = 0x0E75, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var near = EffectAt(treeInFront ? 1752 : 1756);
        var far = EffectAt(treeInFront ? 1751 : straddlesTree ? 1753 : 1755);
        var effects = new List<GameObject> { near, far };
        var prior = new Static(world) { Graphic = 0x0E75, X = 1371, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var late = new List<GameObject> { prior, tree };
        if (transparentEffects)
        {
            late.InsertRange(0, effects);
            effects.Clear();
        }
        RenderLists.DrawWorldEffectsAndTransparency(batcher, effects, late, sbyte.MaxValue);

        // A covered pixel: the opaque tree replaces colour; additive effects add colour.
        // Larger Legacy Z is nearer (the orthographic projection reverses it).
        float stored = float.NegativeInfinity;
        int effectContributions = 0;
        for (int i = 0; i < capture.States.Count; i++)
        {
            float depth = capture.Depths[i];
            var state = capture.States[i];
            // The shadow has separate coverage: this probe is on the opaque body.
            if (capture.Modes[i] == SpriteCaptureMode.Shadow) continue;
            if (depth < stored) continue;
            if (state.DepthBufferWriteEnable)
            {
                stored = depth;
                effectContributions = 0;
            }
            else
            {
                effectContributions++;
            }
        }
        Assert.Equal(treeInFront ? 0 : straddlesTree ? 1 : 2, effectContributions);
        Assert.Equal(2, capture.States.Count(s => !s.DepthBufferWriteEnable));
        Assert.True(capture.Modes.LastIndexOf(SpriteCaptureMode.Shadow) >
            capture.States.FindLastIndex(s => !s.DepthBufferWriteEnable));
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
    }

    [Fact]
    public void OpaqueStaticShadowKeepsItsLatePositionAndNoEffectOrder()
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var tree = new Static(world) { Graphic = 0x0E75, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        RenderLists.DrawWorldEffectsAndTransparency(batcher, new(), new() { tree }, sbyte.MaxValue);
        Assert.Equal(new[] { SpriteCaptureMode.Shadow, SpriteCaptureMode.Normal }, capture.Modes);

        capture.Modes.Clear();
        capture.Depths.Clear();
        capture.States.Clear();
        var effect = TestEffect(world: world);
        effect.PriorityZ = -31;
        var before = new DepthMarker(capture) { PriorityZ = 90, AlphaHue = 178 };
        var after = new DepthMarker(capture) { PriorityZ = 100, AlphaHue = 178 };
        RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, new() { before, tree, after }, sbyte.MaxValue);
        Assert.Equal(new[] { true, false, true, true, true }, capture.States.Select(s => s.DepthBufferWriteEnable));
        Assert.Equal(SpriteCaptureMode.Shadow, capture.Modes[3]);
        Assert.Equal(before.CalculateDepthZ(), capture.Depths[2]);
        Assert.Equal(after.CalculateDepthZ(), capture.Depths[4]);
        // On shadow-only pixels the body/before/after have no coverage. If the shadow
        // moves into the opaque prepass, its nearer depth wrongly rejects this effect.
        Assert.True(capture.Depths[1] < capture.Depths[3]);
        float stored = float.NegativeInfinity;
        int acceptedEffects = 0;
        foreach (int i in new[] { 1, 3 })
        {
            if (capture.Depths[i] < stored) continue;
            if (capture.States[i].DepthBufferWriteEnable) stored = capture.Depths[i];
            else acceptedEffects++;
        }
        Assert.Equal(1, acceptedEffects);
    }

    [Fact]
    public void StaticOpacityExcludesFadingSpectralAndShaderCot()
    {
        using var seam = EffectSeam(profile: true);
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        var tree = new Static(world) { Graphic = 0x0E75, AlphaHue = byte.MaxValue };
        ref var data = ref seam.Game.UO.FileManager.TileData.StaticData[0x0E75];
        data.Flags = TileFlag.Foliage;
        Assert.True(tree.HasOpaqueWorldSprite);
        tree.AlphaHue = 178;
        Assert.False(tree.HasOpaqueWorldSprite);
        tree.AlphaHue = byte.MaxValue;
        tree.Hue = 0x4001;
        Assert.False(tree.HasOpaqueWorldSprite);
        tree.Hue = 0;
        data.Flags = 0;
        data.Height = 20;
        Assert.True(tree.TransparentTest(world.Player.Z + 5));
        Assert.False(tree.HasOpaqueWorldSprite);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void OpaquePrepassPreservesEqualDepthBodyOrder(bool staticFirst, bool equalDepthEffect, bool sourceAttached)
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var tree = new Static(world) { Graphic = 0x0E75, Hue = 3, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var multi = new Multi(world) { Graphic = 0x0E75, Hue = 2, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var effect = TestEffect(world: world);
        effect.X = 1372;
        effect.Y = equalDepthEffect && !sourceAttached ? (ushort)1754 : (ushort)1756;
        effect.PriorityZ = 4;
        if (sourceAttached)
        {
            world.Writer.MoveMobile(world.Player, 1372, 1753, 0);
            world.Player.PriorityZ = 4;
            ref var state = ref effect.EcsEntity.GetComponent<EffectState>();
            state.Ends = EffectState.END_SOURCE | EffectState.END_SOURCE_MOBILE;
            state.SourceEntity = world.Player.EcsEntity;
            state.SourceSerial = world.Player.Serial;
        }
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        // An intervening depth must not hide a tie on another tile in the same diagonal.
        var between = new DepthMarker(capture) { PriorityZ = -100 };
        var late = staticFirst ? new List<GameObject> { tree, between, multi } : new List<GameObject> { multi, between, tree };
        RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, late, sbyte.MaxValue);
        var bodyHues = capture.Hues.Where(h => h.Y == ShaderHueTranslator.SHADER_HUED).Select(h => h.X).ToArray();
        Assert.Equal(staticFirst ? new[] { 2f, 1f } : new[] { 1f, 2f }, bodyHues);
        int effectIndex = capture.States.FindIndex(s => !s.DepthBufferWriteEnable);
        int firstBody = capture.Hues.FindIndex(h => h.Y == ShaderHueTranslator.SHADER_HUED);
        if (equalDepthEffect) Assert.True(effectIndex < firstBody);
        Assert.Equal(SpriteCaptureMode.Shadow, capture.Modes.Last(m => m != SpriteCaptureMode.Normal));
    }

    [Fact]
    public void OpaquePrepassDoesNotCrossAnEarlierRetainedShadowAtEqualDepth()
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var first = new Static(world) { Graphic = 0x0E75, Hue = 2, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var second = new Static(world) { Graphic = 0x0E75, Hue = 3, PriorityZ = -21, AlphaHue = byte.MaxValue };
        var effect = TestEffect(world: world);
        effect.Y = 3;
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, new() { first, second }, sbyte.MaxValue);
        int shadow = capture.Modes.IndexOf(SpriteCaptureMode.Shadow);
        int body = capture.Hues.FindIndex(h => h.X == 2 && h.Y == ShaderHueTranslator.SHADER_HUED);
        Assert.Equal(capture.Depths[shadow], capture.Depths[body]);
        Assert.True(shadow < body);
    }

    [Theory]
    [InlineData("highlight", Constants.HIGHLIGHT_CURRENT_OBJECT_HUE)]
    [InlineData("range", Constants.OUT_RANGE_COLOR)]
    [InlineData("death", Constants.DEAD_RANGE_COLOR)]
    public void SpectralStaticUsesEffectiveOpaqueHueBeforeEffects(string tint, ushort expectedHue)
    {
        using var seam = EffectSeam(profile: true);
        var profile = ProfileManager.CurrentProfile;
        profile.ShadowsEnabled = true;
        profile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage | TileFlag.PartialHue;
        var tree = new Static(world) { Graphic = 0x0E75, Hue = 0x4001, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var previousSelection = SelectedObject.Object;
        try
        {
            profile.HighlightGameObjects = tint == "highlight";
            if (tint == "highlight") SelectedObject.Object = tree;
            profile.NoColorObjectsOutOfRange = tint == "range";
            profile.EnableBlackWhiteEffect = tint == "death";
            if (tint == "death") world.Writer.SetDead(world.Player, true);
            var effect = TestEffect(world: world);
            effect.X = 1372;
            effect.Y = 1756;
            var batcher = TestBatcher();
            var capture = new DepthCapture(batcher);
            batcher.Capture = capture;
            RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, new() { tree }, sbyte.MaxValue);
            Assert.True(tree.HasOpaqueWorldSprite);
            Assert.Equal(new Vector3(expectedHue - 1, ShaderHueTranslator.SHADER_HUED, 1), capture.Hues[0]);
            Assert.True(capture.States[0].DepthBufferWriteEnable);
            Assert.False(capture.States[1].DepthBufferWriteEnable);
        }
        finally
        {
            SelectedObject.Object = previousSelection;
        }
    }

    [Fact]
    public void TransparentEffectsKeepTheirPositionAndDoNotWriteDepth()
    {
        using var seam = EffectSeam();
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        DrawList("DrawWorldRenderList", batcher, new List<GameObject>
        {
            new DepthMarker(capture), TestEffect(), TestEffect(), new DepthMarker(capture), TestEffect()
        });
        Assert.Equal(new[] { true, false, false, true, false }, capture.States.Select(s => s.DepthBufferWriteEnable));
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectFlushFailureRestoresDepthWithQueuedSprite(bool transparent)
    {
        using var seam = EffectSeam();
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher) { QueueSprite = true };
        batcher.Capture = capture;
        // Decline capture so the real draw queues a sprite; its flush fails on the absent device.
        var error = Assert.Throws<TargetInvocationException>(() => DrawList(
            transparent ? "DrawWorldRenderList" : "DrawEffectRenderList", batcher, new List<GameObject> { TestEffect() }));
        Assert.IsType<NullReferenceException>(error.InnerException);
        Assert.Contains("FlushQueue", error.InnerException!.StackTrace);
        Assert.Single(capture.States);
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
        Assert.Equal(0, QueueField.GetValue(batcher));
    }

    [Fact]
    public void TransparentEffectBoundaryFlushFailureRestoresDepthOnlyOnce()
    {
        using var seam = EffectSeam();
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher) { QueueSprite = true };
        batcher.Capture = capture;
        var suppress = typeof(UltimaBatcher2D).GetField("_suppress", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var suppressMark = typeof(UltimaBatcher2D).GetField("_suppressMark", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int thread = Environment.CurrentManagedThreadId;
        int failedFlushes = 0;
        Exception? failedException = null;
        void OnFailure(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (Environment.CurrentManagedThreadId != thread || args.Exception is not NullReferenceException ||
                args.Exception.StackTrace?.Contains("FlushQueue") != true)
                return;
            // Reflection may deliver the same exception again across the extracted stage boundary.
            if (ReferenceEquals(failedException, args.Exception)) return;
            failedException = args.Exception;
            failedFlushes++;
            // Poison suppression after the real queued draw fails: a redundant empty flush now throws,
            // making an otherwise invisible second restoration observable without a production hook.
            suppress.SetValue(batcher, true);
            suppressMark.SetValue(batcher, -1);
        }
        AppDomain.CurrentDomain.FirstChanceException += OnFailure;
        try
        {
            var error = Assert.Throws<TargetInvocationException>(() => DrawList(
                "DrawWorldRenderList", batcher, new List<GameObject> { TestEffect(), new DepthMarker(capture) }));
            Assert.IsType<NullReferenceException>(error.InnerException);
            Assert.Contains("FlushQueue", error.InnerException!.StackTrace);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= OnFailure;
            suppress.SetValue(batcher, false);
            suppressMark.SetValue(batcher, 0);
        }
        Assert.Equal(1, failedFlushes);
        Assert.False(Assert.Single(capture.States).DepthBufferWriteEnable);
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
        Assert.Equal(0, batcher.PendingSprites);
        capture.QueueSprite = false;
        DrawList("DrawWorldRenderList", batcher, new List<GameObject> { new DepthMarker(capture) });
        Assert.Equal(new[] { false, true }, capture.States.Select(s => s.DepthBufferWriteEnable));
        Assert.Equal(0, batcher.PendingSprites);
    }

    [Fact]
    public void EmptyEffectListDoesNotFlushPendingWorldSprites()
    {
        var batcher = TestBatcher();
        QueueField.SetValue(batcher, 1);
        DrawList("DrawEffectRenderList", batcher, new List<GameObject>());
        Assert.Equal(1, QueueField.GetValue(batcher));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuLightningUsesDepthReadAndRestoresDefault(bool flushThrows)
    {
        using var seam = EffectSeam();
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher) { QueueSprite = flushThrows };
        batcher.Capture = capture;
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        var error = Record.Exception(() => Assert.True(gpu.DrawEffect(batcher, TestEffect(lightning: true), .5f)));
        if (flushThrows)
        {
            Assert.IsType<NullReferenceException>(error);
            Assert.Contains("FlushQueue", error.StackTrace);
            Assert.Equal(0, QueueField.GetValue(batcher));
        }
        else
        {
            Assert.Null(error);
        }
        Assert.False(Assert.Single(capture.States).DepthBufferWriteEnable);
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectEntryFlushFailureRestoresDefault(bool transparent)
    {
        var batcher = TestBatcher();
        QueueField.SetValue(batcher, 1);
        var error = Assert.Throws<TargetInvocationException>(() => DrawList(
            transparent ? "DrawWorldRenderList" : "DrawEffectRenderList", batcher, new List<GameObject> { TestEffect() }));
        Assert.IsType<NullReferenceException>(error.InnerException);
        Assert.Contains("FlushQueue", error.InnerException!.StackTrace);
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
        Assert.Equal(0, QueueField.GetValue(batcher));
    }

    [Fact]
    public void BakedRanksBeforeSaturationPreserveLegacyInsertionOrder()
    {
        var sprites = BakeSameTileStatics();
        for (int i = 0; i < 7; i++) AssertOpaque(sprites[i], sprites[i + 1], $"rank{i + 1}", 200, true);
    }

    [Fact(Skip = "fix 2 parked: saturated opaque ranks collide; insertion reversal cannot reproduce Legacy runtime texture groups")]
    public void BakedRanksSevenEightNinePreserveLegacyInsertionOrder()
    {
        var sprites = BakeSameTileStatics();
        foreach (int i in new[] { 7, 8, 9 }) Trace(sprites[i], 200);
        AssertOpaque(sprites[7], sprites[8], "rank8", 200, true);
        AssertOpaque(sprites[8], sprites[9], "rank9", 200, true);
    }

    [Fact(Skip = "fix 2 parked: saturated opaque ranks collide; insertion reversal cannot reproduce Legacy runtime texture groups")]
    public void BakedSaturatedOpaqueTiesKeepTranslucentAndObjectMappings()
    {
        var sprites = BakeSameTileStatics(mixed: true);
        AssertOpaque(sprites[7], sprites[9], "rank9", 200, true);
        Assert.True(sprites[8].Gpu.Translucent);
        Assert.Equal(8, sprites[8].GpuOrdinal);
    }

    [Theory]
    [InlineData(InstanceBlend.NormalOrdered)]
    [InlineData(InstanceBlend.Screen)]
    public void PremultipliedEffectsKeepAnInclusiveRunWithoutCustomBlends(InstanceBlend blend)
    {
        var runBlend = (InstanceBlend)typeof(WorldRenderer)
            .GetMethod("TranslucentRunBlend", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { blend })!;
        Assert.Equal(InstanceBlend.NormalOrdered, runBlend);
        Assert.True(GpuAccepts(.5f, .5f, true, true));
        Assert.False(GpuAccepts(.5f, .5f, true, false));
    }

    [Fact]
    public void EarlierBakedTranslucentRankDoesNotBlendOverLaterOpaqueRank()
    {
        var sprites = BakeSameTileStatics(mixed: true);
        var earlier = sprites[8];
        var later = sprites[9];
        RequireOverlap(earlier, later);
        Assert.Equal(earlier.Legacy.Depth, later.Legacy.Depth);
        // Legacy draws the translucent object before the fully covering later opaque object.
        bool gpuContributes = GpuAccepts(GpuWindow(earlier, 200), GpuWindow(later, 200), true, false);
        Assert.False(gpuContributes);
    }

    [Fact]
    public void BakedSaturatedTiesAcrossTexturesMatchLegacyLastTextureGroup()
    {
        var sprites = BakeSameTileStatics(twoTextures: true);
        // A contains ranks 0..6,8,9; B contains rank 7. Legacy's last group is B.
        Assert.Equal(9, sprites[7].LegacyOrdinal);
        foreach (int rank in new[] { 8, 9 })
            AssertOpaque(sprites[rank], sprites[7], "rank7", 200, true);
    }

    [Fact(Skip = "fix 1 parked: cells 36/Z=0 and 44/Z=-100 share key 2614695; GPU keeps the first cell, Legacy accepts the last")]
    public void BakedSaturatedTiesAcrossCellsPreserveLegacyWinner()
    {
        var sprites = BakeSameTileStatics(adjacent: true);
        Assert.Equal(2614695u, sprites[9].Gpu.Depth);
        Assert.Equal(sprites[9].Gpu.Depth, sprites[19].Gpu.Depth);
        AssertOpaque(sprites[9], sprites[19], "cell44/rank9", 200, true);
    }

    private Resolved[] BakeSameTileStatics(bool mixed = false, bool adjacent = false, bool twoTextures = false)
    {
        // Exercise the actual baker's rank assignment; feeding rank=8 to DepthKeyD would miss the extraction path.
        var previous = BakeJob.Pack;
        string path = Path.Combine(Path.GetTempPath(), $"gpu-parity-{Guid.NewGuid():N}.bin");
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            void Set(string field, object value) => typeof(PackSet).GetField(field, BindingFlags.Public | BindingFlags.Instance)!.SetValue(pack, value);
            Set("RegionBlocks", 1);
            Set("Sprites", _tables.Sprites);
            Set("Texmaps", Array.Empty<SpriteEntry>());
            Set("Land", new[] { new LandTileData { PackFlags = TilePackFlags.NoDraw } });
            var data = new StaticTileData[0x4000];
            var baseSprite = _tables.Sprites[0x4000 + 0x0E75];
            for (int i = 0; i < 10; i++)
            {
                _tables.Sprites[0x4000 + 0x0E80 + i] = adjacent && i < 7 ? new SpriteEntry { Page = PackConst.NoPage } : baseSprite;
                if (mixed && i == 8) data[0x0E80 + i].Flags = TileFlags.Translucent;
            }
            // Use ChunkMesh's real first-seen texture buckets, with device-free texture identities.
            var textureA = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
            var textureB = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
            var textures = Enumerable.Range(0, 10).Select(i => twoTextures && i == 7 ? textureB : textureA).ToArray();
            var buckets = new TextureBucketTracker(2);
            foreach (var texture in textures) buckets.Count(texture);
            Assert.Equal(10, buckets.ComputeOffsets());
            var legacyOrdinals = textures.Select(texture => buckets.GetNextIndex(texture)).ToArray();
            Set("Statics", data);
            Set("BakeTranslucentAlpha", mixed);
            Set("HueCount", 3000);
            BakeJob.Pack = pack;
            var statics = Enumerable.Range(0, adjacent ? 20 : 10).Select(i => new StaticCell
            {
                Graphic = (ushort)(0x0E80 + i % 10), X = 4, Y = (byte)(4 + i / 10),
                Z = (sbyte)(-100 * (i / 10)), Hue = (ushort)(i % 10 + 1)
            }).ToArray();
            RegionFile.Write(path, new RegionHeader { BlocksW = 1, BlocksH = 1 }, new[] { new BlockData(new LandCell[64], statics) }, false);
            var region = new Region { Rx = 12, Ry = 12, BlocksW = 1, BlocksH = 1, Data = File.ReadAllBytes(path) };
            var job = new BakeJob { Bx = 12, By = 12 };
            job.Regions[4] = region;
            job.Run();
            Assert.Equal(adjacent ? 6 : 10, job.Count);
            Assert.Equal(mixed ? 1 : 0, job.TranslucentCount);
            if (mixed) Assert.Equal(8, job.Translucent[0]);
            var result = new Resolved[adjacent ? 20 : 10];
            for (int i = 0; i < job.Count; i++)
            {
                int rank = (int)(job.Instances[i].PageHue >> 16);
                Assert.InRange(rank, 0, 9);
                int cell = (int)(job.Keys[i] >> 25), tile = (cell - 36) / 8;
                Assert.Null(result[tile * 10 + rank]);
                Assert.Equal(BakeJob.ObjectKey(cell, true, tile * -100, 0x0E80 + rank), job.Keys[i]);
                result[tile * 10 + rank] = Item(tile == 0 ? $"rank{rank}" : $"cell44/rank{rank}", 100, 100 + tile, tile * -100, hue: (ushort)(rank + 1)) with
                {
                    Gpu = job.Instances[i], GpuOrdinal = i, LegacyOrdinal = tile * 10 + legacyOrdinals[rank]
                };
            }
            return result;
        }
        finally
        {
            BakeJob.Pack = previous;
            File.Delete(path);
        }
    }
}
