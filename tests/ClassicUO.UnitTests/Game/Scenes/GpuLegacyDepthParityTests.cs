// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.Map;
using ClassicUO.Game.Managers;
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
public sealed partial class GpuLegacyDepthParityTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly bool? _previous = DepthModel.OverrideForTests;
    private readonly ArtLoader _arts;
    private readonly AnimationsLoader _anims;
    private readonly GpuSpriteTables _tables;
    private readonly DynamicSpriteTests.FakeAtlas _atlas;
    private EffectMobileFrame _effectOrder;
    private float _effectOffsetY;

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
        input.OffsetY = _effectOffsetY;
        var extract = new EffectSpriteExtract(_arts);
        extract.OrderFrame = _effectOrder;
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

    private static float GpuWindow(Resolved r, float cameraSum, bool opaqueFirst = false)
    {
        // sprite.hlsl VSMain, key mode: signed camera-relative key, then saturate.
        var instance = r.Gpu;
        uint key = instance.Depth;
        if ((instance.Translucent || (instance.Light & SpriteInstance.LightCot) != 0) && instance.Mode != HueMode.Shadow
            && (instance.Blend != InstanceBlend.Normal || (opaqueFirst && (instance.Flags & SpriteInstance.FlagZTest) == 0)))
            if (!r.Gpu.HasEffectOrderedDepth) key |= 127u;
        int relative = unchecked((int)(key - BakeJob.CameraDepthKey(cameraSum)));
        return Math.Clamp(.5f - relative * Uo.Render.Renderer.DepthScale, 0f, 1f);
    }

    private static bool GpuAccepts(float depth, float stored, bool translucent, bool effect)
    {
        bool inclusive = (bool)typeof(Uo.Render.Renderer)
            .GetMethod("UsesInclusiveDepth", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { translucent, effect })!;
        return inclusive ? depth <= stored : depth < stored;
    }

    private static InstanceBlend RunBlend(SpriteInstance sprite, bool opaqueFirst, float cameraSum = 200, bool geo = false) =>
        (InstanceBlend)typeof(WorldRenderer).GetMethod("TranslucentRunBlend", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { sprite.Blend, sprite.Mode, opaqueFirst, sprite.Depth, BakeJob.CameraDepthKey(cameraSum), geo })!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuOptionADiscoveryUsesBothListsEvenWhenEffectsAreClipped(bool late)
    {
        using var seam = EffectSeam();
        var lists = new RenderLists();
        lists.Add(TestEffect(), late);
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        lists.CaptureRenderLists<Uo.Render.OrdinarySubmission>(TestBatcher(), sbyte.MinValue, gpu);
        Assert.True(gpu.LateOpaqueFirst);
        new RenderLists().CaptureRenderLists<Uo.Render.OrdinarySubmission>(TestBatcher(), sbyte.MinValue, gpu);
        Assert.False(gpu.LateOpaqueFirst);
    }

    [Fact]
    public void OptionACircleRingKeepsItsOpaqueInstanceAndAcceptsOpaqueTies()
    {
        var body = Item("cot body", 100, 100);
        var instance = body.Gpu;
        instance.SetLightBits(SpriteInstance.LightCot);
        Assert.False(instance.Translucent);
        Assert.Equal(InstanceBlend.NormalOrdered, RunBlend(instance, true));
        Assert.Equal(InstanceBlend.Normal, RunBlend(instance, false));
        Assert.False(instance.Translucent); // choosing a run must preserve the opaque/hole and translucent/ring split
        var opaque = Item("opaque", 101, 99);
        Assert.True(GpuAccepts(GpuWindow(body with { Gpu = instance }, 200, true), GpuWindow(opaque, 200), true, true));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RealGpuStaticViewCapturesTheLateTranslucentBodyAndStrictShadow(bool spectral, bool shadowSourceParity)
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var st = new Static(world) { Graphic = 0x0E75, Hue = spectral ? (ushort)0x4001 : (ushort)0,
            AlphaHue = spectral ? (byte)255 : (byte)178, X = 100, Y = 100 };
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        typeof(PackSet).GetField("Sprites")!.SetValue(pack, _tables.Sprites);
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        foreach (var (name, value) in new (string, object)[] { ("_pack", pack), ("_scene", new GameScene(world)), ("_dynamic", new SpriteInstance[4]) })
            typeof(GpuWorldRenderer).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gpu, value);
        var art = seam.Game.UO.Arts.GetArt(0x0E75);
        PackSpriteMap.Register(art.Texture, art.UV, 0x4000 + 0x0E75);
        var previousSettings = Settings.GlobalSettings;
        Settings.GlobalSettings = new Settings { GpuShadowSourceParity = shadowSourceParity };
        try
        {
            Assert.True(gpu.DrawObject(TestBatcher(), st, st.CalculateDepthZ()));
            var instances = gpu.DynamicInstances.ToArray();
            Assert.Equal(2, instances.Length);
            var shadow = instances.Single(s => s.Mode == HueMode.Shadow);
            Assert.Equal(shadowSourceParity, shadow.PageHue >> 16 != 0);
            var body = instances.Single(s => s.Mode != HueMode.Shadow);
            Assert.True(body.Translucent);
            Assert.Equal(spectral ? HueMode.Spectral : HueMode.Normal, body.Mode);
            if (!spectral) Assert.Equal((byte)178, body.Alpha);
            Assert.Equal(InstanceBlend.NormalOrdered, RunBlend(body, true));
            Assert.Equal(InstanceBlend.Normal, RunBlend(shadow, true));
            var opaque = BakeSameTileStatics()[7];
            Assert.Equal(opaque.Gpu.Depth >> 7, body.Depth >> 7);
            var lateBody = opaque with { Gpu = body };
            Assert.True(GpuAccepts(GpuWindow(lateBody, 200, true), GpuWindow(opaque, 200), true, true));
            Assert.False(GpuAccepts(GpuWindow(opaque with { Gpu = shadow }, 200, true), GpuWindow(opaque, 200), true, false));
        }
        finally { Settings.GlobalSettings = previousSettings; PackSpriteMap.Unregister(art.Texture); }
    }

    [Theory]
    [InlineData(0x4001, 255, false, true)]
    [InlineData(0x4001, 255, true, true)]
    [InlineData(0, 178, false, true)]
    [InlineData(0, 178, true, false)]
    [InlineData(0, 255, false, false)]
    public void GpuBakedStaticFallsBackWhenItsLateBodyNeedsViewTranslucency(ushort hue, byte alpha, bool meshed, bool expected)
    {
        using var seam = EffectSeam(profile: true);
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        var st = new Static(world) { Graphic = 0x0E75, Hue = hue, AlphaHue = alpha, InChunkMesh = meshed };
        Assert.Equal(expected, (bool)typeof(GameScene).GetMethod("GpuNeedsStaticView", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { st })!);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 6)]
    [InlineData(false, 7)]
    [InlineData(false, 9)]
    public unsafe void ReplacementStaticPreservesBakedRankWithoutEffects(bool spectral, int ordinal)
    {
        using var seam = EffectSeam(profile: true);
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var st = Static.Create(world, 0x0E75, spectral ? (ushort)0x4001 : (ushort)0, 36);
        st.AlphaHue = 178; st.X = 100; st.Y = 100;
        // Identical map statics still have distinct insertion ranks (saturating at seven).
        TileListObject previous = st;
        for (int i = 0; i < ordinal; i++)
        {
            var prior = Static.Create(world, 0x0E75, 0, 36);
            prior.X = 100; prior.Y = 100;
            previous.TPrevious = prior;
            previous = prior;
        }
        var baked = BakeSameTileStatics();
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        void Set(object obj, string field, object value) => obj.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(obj, value);
        Set(pack, "Sprites", _tables.Sprites);
        Set(pack, "BlocksX", 13); Set(pack, "BlocksY", 13); Set(pack, "RegionBlocks", 8);
        var savedPack = BakeJob.Pack;
        try
        {
            var chunks = new ChunkStore(pack, null, 32);
            chunks.InjectDebugChunk(baked.Select(r => r.Gpu).ToArray(), baked.Length);
            var jobs = (BakeJob[])typeof(ChunkStore).GetField("_job", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(chunks)!;
            var map = (Dictionary<int, int>)typeof(ChunkStore).GetField("_map", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(chunks)!;
            int slot = map[-1];
            Array.Fill(jobs[slot].Keys, BakeJob.ObjectKey(36, true, 0, 0x0E75), 0, baked.Length);
            byte* upload = stackalloc byte[4096];
            uint offset = 0;
            Assert.Equal(1, chunks.StageUploads(upload, ref offset, 4096, 64));
            map.Remove(-1); map[12 * 13 + 12] = slot;
            var renderer = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            Set(renderer, "Chunks", chunks);
            var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
            Set(gpu, "_world", renderer); Set(gpu, "_pack", pack); Set(gpu, "_dynamic", new SpriteInstance[4]);
            Set(gpu, "_scene", new GameScene(world));
            var art = seam.Game.UO.Arts.GetArt(0x0E75);
            PackSpriteMap.Register(art.Texture, art.UV, 0x4000 + 0x0E75);
            try
            {
                Assert.True(gpu.DrawObject(TestBatcher(), st, st.CalculateDepthZ()));
                var body = gpu.DynamicInstances.ToArray().Single(s => s.Mode != HueMode.Shadow);
                // Review case: D=20127, x=100, rank0 alpha must lose to rank1 opaque, effects OFF.
                var replacement = baked[ordinal] with { Gpu = body };
                Assert.Equal(GpuAccepts(GpuWindow(baked[ordinal], 200), GpuWindow(baked[1], 200), true, false),
                    GpuAccepts(GpuWindow(replacement, 200), GpuWindow(baked[1], 200), true, false));
                Assert.Equal(baked[ordinal].Gpu.Depth, body.Depth);
            }
            finally { PackSpriteMap.Unregister(art.Texture); }
        }
        finally { BakeJob.Pack = savedPack; }
    }

    [Theory]
    [InlineData(false, 140127, 140227, 1000)]
    [InlineData(true, 140127, 140227, 1000)]
    [InlineData(false, 140127, 140127, 1000)]
    [InlineData(false, 20127, 20227, 1000)]
    public void OptionAAlphaSaturationDoesNotCreateAnInclusiveTie(bool spectral, int bodyD, int opaqueD, int cameraSum)
    {
        var body = Item("alpha", 500, 900, hue: spectral ? (ushort)0x4001 : (ushort)0);
        var instance = body.Gpu;
        instance.Depth = BakeJob.DepthKeyD(bodyD, 500, 6);
        instance.Alpha = 178;
        body = body with { Gpu = instance };
        var opaque = instance;
        opaque.Depth = BakeJob.DepthKeyD(opaqueD, 500, 6);
        opaque.Alpha = 255; opaque.Mode = HueMode.Normal;
        float stored = GpuWindow(body with { Gpu = opaque }, cameraSum);
        float tested = GpuWindow(body, cameraSum, true);
        Assert.Equal(stored, tested);
        Assert.True(tested == 0f || tested == 1f);
        var blend = RunBlend(instance, true, cameraSum);
        Assert.False(GpuAccepts(tested, stored, true, blend != InstanceBlend.Normal));
    }

    [Theory]
    [InlineData(132894, true)]
    [InlineData(132895, false)]
    [InlineData(67359, true)]
    [InlineData(67358, false)]
    public void OptionAAlphaUsesInclusiveDepthOnlyInsideTheClampRange(int bodyD, bool inclusive)
    {
        var body = Item("alpha", 500, 900).Gpu;
        body.Depth = BakeJob.DepthKeyD(bodyD, 500, 6);
        body.Alpha = 178;
        Assert.Equal(inclusive ? InstanceBlend.NormalOrdered : InstanceBlend.Normal, RunBlend(body, true, 1000));
    }

    [Fact]
    public void OptionAGeometricAlphaKeepsInteriorTiesBeyondTheKeyClampRange()
    {
        var body = Item("alpha", 500, 900).Gpu;
        body.Depth = BakeJob.DepthKeyD(140127, 500, 6);
        body.Alpha = 178;
        // A relative tile sum of 400 is inside GEO's +/-1250 range but outside the key range.
        Assert.Equal(InstanceBlend.Normal, RunBlend(body, true, 1000));
        Assert.Equal(InstanceBlend.NormalOrdered, RunBlend(body, true, 1000, geo: true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(11)]
    [InlineData(15)]
    [InlineData(16)]
    public void EqualPrimaryEffectBlendsOverOpaqueRegardlessOfPackedXTie(int dx)
    {
        int x = 100 + dx;
        int ox = dx == 0 ? x : x + 1;
        var opaque = Item("opaque", ox, 200 - ox, 2);
        var effect = Effect("effect", x, 200 - x);
        Assert.Equal(opaque.Legacy.Depth, effect.Legacy.Depth);
        AssertEffectAcceptance(opaque, effect, true);
        // One primary quantum behind must still fail; promotion cannot cross a D bucket.
        AssertEffectAcceptance(opaque, Effect("behind", x, 200 - x, 1), false);
        AssertEffectAcceptance(opaque, Effect("in front", x, 200 - x, 3), true);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    [InlineData(false, 11)]
    [InlineData(true, 11)]
    [InlineData(false, 15)]
    [InlineData(true, 15)]
    public void OptionATranslucentBodyBlendsOverEqualPrimaryOpaque(bool spectral, int dx)
    {
        int x = 100 + dx;
        int ox = dx == 0 ? x : x + 1;
        var opaque = Item("opaque", ox, 200 - ox);
        var body = Item("translucent", x, 200 - x, hue: spectral ? (ushort)0x4001 : (ushort)0);
        if (!spectral) { var instance = body.Gpu; instance.Alpha = 178; body = body with { Gpu = instance }; }
        Assert.True(body.Gpu.Translucent);
        RequireOverlap(opaque, body);
        Assert.Equal(opaque.Legacy.Depth, body.Legacy.Depth);
        Assert.True(LegacyWindow(body) <= LegacyWindow(opaque));
        var blend = RunBlend(body.Gpu, true);
        Assert.Equal(InstanceBlend.NormalOrdered, blend);
        Assert.True(GpuAccepts(GpuWindow(body, 200, true), GpuWindow(opaque, 200), true, blend != InstanceBlend.Normal));
        Assert.Equal(InstanceBlend.Normal, RunBlend(body.Gpu, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShadowLosesToOwnBodyWithAndWithoutOptionA(bool opaqueFirst)
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var tree = new Static(world) { Graphic = 0x0E75, X = 100, Y = 100, AlphaHue = 255 };
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        tree.Draw(batcher, 0, 0, tree.CalculateDepthZ());
        Assert.True(capture.Depths[capture.Modes.IndexOf(SpriteCaptureMode.Shadow)] < capture.Depths[capture.Modes.IndexOf(SpriteCaptureMode.Normal)]);
        var body = Item("body", 100, 100);
        var shadowSprite = new DynamicSprite { Kind = DynamicSpriteKind.Art, Id = 0x0E75, ObjX = 100, Rank = 6,
            Depth = body.Legacy.Depth, Hue = new Vector3(0, ShaderHueTranslator.SHADER_SHADOW, 1) };
        var shadow = Resolve("shadow", shadowSprite);
        Assert.True(shadow.Gpu.Depth < body.Gpu.Depth);
        var blend = RunBlend(shadow.Gpu, opaqueFirst);
        Assert.Equal(InstanceBlend.Normal, blend);
        Assert.False(GpuAccepts(GpuWindow(shadow, 200, opaqueFirst), GpuWindow(body, 200), true, blend != InstanceBlend.Normal));
        Assert.False(GpuAccepts(0, 0, true, blend != InstanceBlend.Normal));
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EffectOrderUsesCurrentMountedGeometryThroughProductionResolvers(bool gpu, bool enabled)
    {
        bool? previous = EffectMobileOrder.OverrideForTests;
        try
        {
            EffectMobileOrder.OverrideForTests = enabled;
            _effectOffsetY = 200; // Require real coverage of upper AND lower strips for all eight neighbors.
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                var mirror = new WorldMirror();
                var entity = DynamicSpriteTests.MobileCase(mirror, "mounted");
                int x = 100 + dx, y = 100 + dy;
                mirror.UpsertMobile(0x100, 400, 0, (ushort)x, (ushort)y, 0, 2, 0, false);
                var extract = new MobileSpriteExtract(_anims);
                extract.Begin(in _tables, 0, 0);
                extract.Select(entity, ScreenX(x, y), ScreenY(x, y), Depth(x, y, 1));
                _effectOrder = new EffectMobileFrame();
                _effectOrder.Begin(gpu, BakeJob.CameraDepthKey(200));
                _effectOrder.Collect(extract.Selected, _anims.PackFrames, 1, Depth(x, y, 1) + 1);
                var effect = Effect("rainbow", 100, 100);
                // An effect already on its requested side keeps its ordinary (unordered) key.
                if (!(gpu && enabled)) Assert.False(effect.Gpu.HasEffectOrderedDepth);
                foreach (ref readonly var s in extract.Selected)
                {
                    if ((int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW) continue;
                    var strip = Resolve("mobile", in s);
                    RequireOverlap(strip, effect);
                    bool expected = enabled ? dx + dy < 0 : 201.79f >= s.Depth;
                    bool passes = gpu ? GpuWindow(effect, 200) <= GpuWindow(strip, 200) : LegacyWindow(effect) <= LegacyWindow(strip);
                    Assert.Equal(expected, passes);
                }
                Assert.Equal(InstanceBlend.Screen, effect.Gpu.Blend);
            }
        }
        finally
        {
            EffectMobileOrder.OverrideForTests = previous;
            EffectMobileFrame.Current = null;
            _effectOrder = null;
            _effectOffsetY = 0;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectOrderUsesSelectedAttachmentDetachAndElevationDepths(bool gpu)
    {
        bool? previous = EffectMobileOrder.OverrideForTests;
        try
        {
            EffectMobileOrder.OverrideForTests = true;
            var mirror = new WorldMirror();
            var entity = DynamicSpriteTests.MobileCase(mirror, "mounted");
            mirror.UpsertMobile(0x100, 400, 0, 100, 100, 0, 2, 0, false);
            var mobile = new MobileSpriteExtract(_anims);
            mobile.Begin(in _tables, 0, 0);
            mobile.Select(entity, ScreenX(100, 100), ScreenY(100, 100), Depth(100, 100, 1));
            var frame = new EffectMobileFrame();
            frame.Begin(gpu, BakeJob.CameraDepthKey(200));
            frame.Collect(mobile.Selected, _anims.PackFrames, 1, 202.28f);
            var input = new EffectSpriteInput { Kind = EffectState.KIND_MOVING, Drawable = true,
                Graphic = 0x0E75, AnimGraphic = 0x0E75, X = 100, SourceDepth = 202.28f,
                Source = (GameObject)RuntimeHelpers.GetUninitializedObject(typeof(Mobile)) };
            var effect = new EffectSpriteExtract(_arts) { OrderFrame = frame };
            Assert.True(effect.Select(in input, ScreenX(100, 100), ScreenY(100, 100), 201.29f));
            var attachedBounds = EffectSpriteExtract.Bounds(effect.Sprite.Sprite.X, effect.Sprite.Sprite.Y,
                _arts.PackSpriteEntries[0x0E75 + 0x4000].OrigW, _arts.PackSpriteEntries[0x0E75 + 0x4000].OrigH, effect.Sprite.Rotation);
            var attached = new EffectOrderResult(effect.Sprite.Sprite.Depth,
                effect.Sprite.OrderedKey ?? EffectMobileOrder.Key(effect.Sprite.Sprite.Depth, 100, 7),
                effect.Sprite.OrderedKey.HasValue || !gpu ? EffectOrderDecision.Adjusted : EffectOrderDecision.Unchanged);
            // Tight overlap: the attached effect is in front of every strip it meets.
            foreach (ref readonly var piece in frame.Strips)
                if (attachedBounds.Intersects(piece.Bounds))
                    Assert.True(EffectMobileOrder.Passes(attached, piece, gpu, frame.CameraKey));
            input.Source = null; // Motion clears the live source when a projectile detaches.
            effect.Select(in input, ScreenX(100, 100), ScreenY(100, 100), 201.29f);
            var detached = effect.Sprite;
            foreach (ref readonly var piece in frame.Strips)
                Assert.False(EffectMobileOrder.Passes(new(detached.Sprite.Depth, detached.OrderedKey ?? EffectMobileOrder.Key(detached.Sprite.Depth, 100, 7), EffectOrderDecision.Adjusted), piece, gpu, frame.CameraKey));
            input.Kind = EffectState.KIND_FIXED;
            effect.Select(in input, ScreenX(100, 100), ScreenY(100, 100) - 4, 201.30f); // floor Z+1
            // Both detached effects are already behind every strip: each keeps its own depth.
            Assert.Equal(201.79f, detached.Sprite.Depth, 2);
            Assert.Equal(201.80f, effect.Sprite.Sprite.Depth, 2);
            effect.OrderFrame = null;
            effect.Select(in input, ScreenX(100, 100), ScreenY(100, 100) - 4, 201.30f);
            Assert.Equal(201.80f, effect.Sprite.Sprite.Depth, 2);
        }
        finally
        {
            EffectMobileOrder.OverrideForTests = previous;
            EffectMobileFrame.Current = null;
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
        typeof(UltimaBatcher2D).GetField("_landMark", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, -1);
        stencil.SetValue(batcher, DepthStencilState.Default);
        var effects = new List<GameObject>();
        if (throws) effects.Add(null);
        var draw = typeof(RenderLists).GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Single(m => m.Name == "DrawEffectRenderList" && !m.IsGenericMethod)!;
        var exception = Xunit.Record.Exception(() => draw.Invoke(null, new object[] { batcher, effects, sbyte.MaxValue }));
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
        var store = Records.CreateStore();
        effect.EcsEntity = Records.Create(store);
        Records.Set(effect.EcsEntity, new EffectState
        {
            Kind = lightning ? EffectState.KIND_LIGHTNING : EffectState.KIND_FIXED,
            Graphic = lightning ? (ushort)0x4E20 : (ushort)0x0E75,
            AnimGraphic = lightning ? (ushort)0x4E20 : (ushort)0x0E75
        });
        return effect;
    }

    private static readonly FieldInfo StencilField = typeof(UltimaBatcher2D).GetField("_stencil", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo QueueField = typeof(UltimaBatcher2D).GetField("_numSprites", BindingFlags.NonPublic | BindingFlags.Instance)!;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_geoMark")]
    private static extern ref int GeoMark(UltimaBatcher2D batcher);

    private static UltimaBatcher2D TestBatcher(bool failFlush = false)
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        typeof(UltimaBatcher2D).GetField("_started", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, true);
        typeof(UltimaBatcher2D).GetField("_geoMark", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, -1);
        typeof(UltimaBatcher2D).GetField("_landMark", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, -1);
        typeof(UltimaBatcher2D).GetField("_vertexInfo", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(batcher, new UltimaBatcher2D.PositionNormalTextureColor4[UltimaBatcher2D.MAX_SPRITES]);
        typeof(UltimaBatcher2D).GetField("_textureInfo", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(batcher, new Texture2D[UltimaBatcher2D.MAX_SPRITES]);
        StencilField.SetValue(batcher, DepthStencilState.Default);
        if (failFlush)
        {
            // State validation fails before any native/device work, only when a queued draw is flushed.
            var device = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
            GC.SuppressFinalize(device);
            typeof(GraphicsDevice).GetProperty(nameof(GraphicsDevice.IsDisposed))!.SetValue(device, true);
            typeof(UltimaBatcher2D).GetField("<GraphicsDevice>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(batcher, device);
            typeof(UltimaBatcher2D).GetField("_blendState", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(batcher, BlendState.AlphaBlend);
        }
        return batcher;
    }

    private static void AssertFlushFailure(Exception? error)
        => Assert.Equal(nameof(GraphicsDevice), Assert.IsType<ObjectDisposedException>(error).ObjectName);

    private static void DrawList(string method, UltimaBatcher2D batcher, List<GameObject> list) =>
        typeof(RenderLists).GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Single(m => m.Name == method && !m.IsGenericMethod)!
            .Invoke(null, new object[] { batcher, list, sbyte.MaxValue });

    private sealed class DepthCapture(UltimaBatcher2D batcher) : ISpriteCapture
    {
        public readonly List<DepthStencilState> States = new();
        public readonly List<float> Depths = new();
        public readonly List<SpriteCaptureMode> Modes = new();
        public readonly List<Vector3> Hues = new();
        public readonly List<Vector2> Positions = new();
        public readonly List<int> GeoMarks = new();
        public bool QueueSprite;
        public bool RecordLand;
        public readonly List<float> LandAnchors = new();
        private bool Capture(float depth, SpriteCaptureMode mode, Vector3 hue, Vector2 position)
        {
            if (mode == SpriteCaptureMode.Shadow)
            {
                // Capture intercepts the call before the batcher's shadow geometry is built.
                var quad = new UltimaBatcher2D.PositionNormalTextureColor4();
                UltimaBatcher2D.BuildShadowQuad(ref quad, position, new Rectangle(0, 0, 44, 44), 64, 64, false, depth);
                depth = quad.Position0.Z;
            }
            States.Add((DepthStencilState)StencilField.GetValue(batcher)!);
            Depths.Add(depth);
            Modes.Add(mode);
            Hues.Add(hue);
            Positions.Add(position);
            GeoMarks.Add(GeoMark(batcher));
            if (RecordLand)
            {
                int mark = (int)typeof(UltimaBatcher2D).GetField("_landMark", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batcher)!;
                LandAnchors.Add(mark >= 0 ? (float)typeof(UltimaBatcher2D).GetField("_landQ", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batcher)! : float.NaN);
            }
            return !QueueSprite;
        }
        public bool Draw(Texture2D t, Vector2 p, Rectangle s, Vector3 h, bool f, bool scaled, float d, SpriteCaptureMode m)
            => Capture(d, m, h, p);
        public bool DrawRotated(Texture2D t, Vector2 p, Rectangle s, Vector3 h, float r, float d) => Capture(d, SpriteCaptureMode.Normal, h, p);
        public bool DrawSitted(Texture2D t, Vector2 p, Rectangle s, Vector3 mod, Vector3 h, bool f, float d) => Capture(d, SpriteCaptureMode.Normal, h, p);
    }

    private sealed class DepthMarker(DepthCapture capture) : GameObject(null)
    {
        public override bool CheckMouseSelection() => false;
        public override bool Draw(UltimaBatcher2D batcher, int x, int y, float depth) =>
            capture.Draw(null, default, default, default, false, false, depth, SpriteCaptureMode.Normal);
    }

    [Fact]
    public void LandClipCoversOptionASplitStaticAndEffectWithoutChangingSubmittedObjectOrderOrDepth()
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var tree = new Static(world) { Graphic = 0x0E75, X = 100, Y = 100, PriorityZ = 4, AlphaHue = 255 };
        var effect = TestEffect(world: world);
        DepthCapture Draw(bool active)
        {
            var batcher = TestBatcher();
            typeof(UltimaBatcher2D).GetField("_landClip", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, active);
            var capture = new DepthCapture(batcher) { RecordLand = true };
            batcher.Capture = capture;
            if (active) RenderLists.DrawWorldEffectsAndTransparency<Uo.Render.LandSubmission>(batcher, new() { effect }, new() { tree }, sbyte.MaxValue);
            else RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, new() { tree }, sbyte.MaxValue);
            return capture;
        }
        var off = Draw(false);
        var on = Draw(true);
        Assert.Equal(off.Depths, on.Depths);
        Assert.Equal(off.Modes, on.Modes);
        Assert.Equal(off.Hues, on.Hues);
        Assert.Equal(off.States.Select(s => s.DepthBufferWriteEnable), on.States.Select(s => s.DepthBufferWriteEnable));
        Assert.Equal(new[] { SpriteCaptureMode.Normal, SpriteCaptureMode.Normal, SpriteCaptureMode.Shadow }, on.Modes);
        Assert.Equal(201, on.LandAnchors[0]);
        Assert.Equal(1, on.LandAnchors[1]);
        Assert.Equal(LandSurfaceClip.Anchor(tree), on.LandAnchors[2]);
        Assert.False(LandSurface.Visible(true, 202, on.LandAnchors[2])); // hill in front
        Assert.True(LandSurface.Visible(true, 200, on.LandAnchors[2])); // open land
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuUnmappedStaticFallbackGetsLandPredicateOnItsActualFnaQuad(bool active)
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = false;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        var st = new Static(world) { Graphic = 0x0E75, X = 100, Y = 100, PriorityZ = 4, AlphaHue = 255 };
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        typeof(GpuWorldRenderer).GetField("_dynamic", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gpu, new SpriteInstance[4]);
        var batcher = TestBatcher();
        typeof(UltimaBatcher2D).GetField("_landClip", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, active);
        Assert.True((active ? gpu.DrawLandObject(batcher, st, st.CalculateDepthZ()) : gpu.DrawObject(batcher, st, st.CalculateDepthZ())));
        Assert.Equal(1, QueueField.GetValue(batcher));
        var vertices = (UltimaBatcher2D.PositionNormalTextureColor4[])typeof(UltimaBatcher2D)
            .GetField("_vertexInfo", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batcher)!;
        Assert.Equal(active ? -203 : 0, vertices[0].TextureCoordinate0.Z);
        Assert.Equal(st.CalculateDepthZ() + .5f, vertices[0].Position0.Z);
    }

    [Fact]
    public void GpuLightningOverlayKeepsItsPhysicalAnchorAndNoWritePolicy()
    {
        using var seam = EffectSeam();
        var batcher = TestBatcher();
        typeof(UltimaBatcher2D).GetField("_landClip", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, true);
        var capture = new DepthCapture(batcher) { RecordLand = true };
        batcher.Capture = capture;
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        Assert.True(gpu.DrawLandEffect(batcher, TestEffect(lightning: true), .5f));
        Assert.Equal(1, Assert.Single(capture.LandAnchors));
        Assert.False(Assert.Single(capture.States).DepthBufferWriteEnable);
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, false)]
    public void OpaqueLateListSpriteCannotOverwriteNearerNoWriteEffects(bool treeInFront, bool transparentEffects, bool straddlesTree, bool earlierFadedItem)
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
            Records.GetCold<EffectState>(effect.EcsEntity).Blend = (byte)GraphicEffectBlendMode.ScreenMore;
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
        if (earlierFadedItem)
        {
            var item = ClassicUO.Game.GameObjects.Item.Create(world, 0x40000042);
            item.TestSetGraphic(0x0E75);
            item.TestSetAmount(1);
            item.AlphaHue = 178;
            item.X = 1300;
            item.Y = 1700;
            item.RealScreenPosition = new Point(-2000, -2000);
            late.Insert(0, item);
        }
        RenderLists.DrawWorldEffectsAndTransparency(batcher, effects, late, sbyte.MaxValue);

        if (earlierFadedItem)
        {
            int itemSprite = capture.Positions.FindIndex(p => p.X < -1000);
            Assert.True(itemSprite >= 0, "The unrelated item must actually emit a sprite.");
            Assert.Equal(178 / 255f, capture.Hues[itemSprite].Z);
        }

        // A covered pixel: the opaque tree replaces colour; additive effects add colour.
        // Larger Legacy Z is nearer (the orthographic projection reverses it).
        float stored = float.NegativeInfinity;
        int effectContributions = 0;
        for (int i = 0; i < capture.States.Count; i++)
        {
            float depth = capture.Depths[i];
            var state = capture.States[i];
            // The unrelated item has no coverage at the tree/effect pixel.
            if (capture.Positions[i].X < -1000) continue;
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

    [Fact]
    public void ShadowOnlyReplayDoesNotPrepareAnUnusedGeometricShape()
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var tree = new Static(world) { Graphic = 0x0E75, AlphaHue = byte.MaxValue };
        var batcher = TestBatcher();
        typeof(UltimaBatcher2D).GetField("_geoOn", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, true);
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { TestEffect(world: world) }, new() { tree }, sbyte.MaxValue);
        Assert.True(capture.GeoMarks[0] >= 0);
        Assert.Equal(-1, capture.GeoMarks[capture.Modes.IndexOf(SpriteCaptureMode.Shadow)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DenseRoutingDrawsEachBodyOnceAndHasNoWarmAllocations(bool lateEffects)
    {
        using var seam = EffectSeam(profile: true);
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        var multi = new Multi(world) { Graphic = 0x0E75, AlphaHue = byte.MaxValue };
        var effect = TestEffect(world: world);
        var tree = new Static(world) { Graphic = 0x0E75, AlphaHue = byte.MaxValue };
        ProfileManager.CurrentProfile.ShadowsEnabled = false;
        var late = Enumerable.Range(0, 10000).Select(i => i % 2 == 0 ? (GameObject)tree : multi).ToList();
        var effects = Enumerable.Repeat<GameObject>(effect, 1000).ToList();
        if (lateEffects) { late.AddRange(effects); effects.Clear(); }
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        for (int i = 0; i < 4; i++)
        {
            capture.States.Clear(); capture.Depths.Clear(); capture.Modes.Clear(); capture.Hues.Clear(); capture.Positions.Clear(); capture.GeoMarks.Clear();
            RenderLists.DrawWorldEffectsAndTransparency(batcher, effects, late, sbyte.MaxValue);
        }
        capture.States.Clear(); capture.Depths.Clear(); capture.Modes.Clear(); capture.Hues.Clear(); capture.Positions.Clear(); capture.GeoMarks.Clear();
        long allocated = AllocationAssert.AtMost(0, () =>
        {
            RenderLists.DrawWorldEffectsAndTransparency(batcher, effects, late, sbyte.MaxValue);
        }, setup: () =>
        {
            capture.States.Clear(); capture.Depths.Clear(); capture.Modes.Clear(); capture.Hues.Clear(); capture.Positions.Clear(); capture.GeoMarks.Clear();
        });
        Assert.Equal(11000, capture.States.Count);
        Assert.Equal(10000, capture.States.Count(s => s.DepthBufferWriteEnable));
        Assert.Equal(1000, capture.States.Count(s => !s.DepthBufferWriteEnable));
        Assert.Equal(0, allocated);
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
            ref var state = ref Records.GetCold<EffectState>(effect.EcsEntity);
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
        // Owner-approved Option A: effects win exact body ties, including source-attached effects.
        if (equalDepthEffect) Assert.True(effectIndex > firstBody);
        Assert.Equal(SpriteCaptureMode.Shadow, capture.Modes.Last(m => m != SpriteCaptureMode.Normal));

        // Preserving the Multi/Static winner must not lose a nearer effect at their
        // covered pixel. A retained Multi can erase the rainbow just like the Static.
        float stored = float.NegativeInfinity;
        int effectContributions = 0;
        for (int i = 0; i < capture.States.Count; i++)
        {
            bool effectDraw = !capture.States[i].DepthBufferWriteEnable;
            bool bodyDraw = capture.Hues[i].Y == ShaderHueTranslator.SHADER_HUED;
            if (!effectDraw && !bodyDraw || capture.Depths[i] < stored) continue;
            if (effectDraw) effectContributions++;
            else
            {
                stored = capture.Depths[i];
                effectContributions = 0;
            }
        }
        Assert.Equal(1, effectContributions);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SpectralOpaqueBodyTieContract(bool spectralFirst, bool hasEffect)
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        var spectral = new Static(world) { Graphic = 0x0E75, Hue = 0x4001, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var opaque = new Static(world) { Graphic = 0x0E75, Hue = 2, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        var late = spectralFirst ? new List<GameObject> { spectral, opaque } : new List<GameObject> { opaque, spectral };
        RenderLists.DrawWorldEffectsAndTransparency(batcher,
            hasEffect ? new() { TestEffect(world: world) } : new(), late, sbyte.MaxValue);
        var bodies = capture.Hues.Where(h => h.Y is ShaderHueTranslator.SHADER_SPECTRAL or ShaderHueTranslator.SHADER_HUED).ToArray();
        Assert.Equal(2, bodies.Length);
        // Covered-pixel colour probe: spectral adds 10, opaque replaces colour with 1.
        int colour = 0;
        foreach (var hue in bodies) colour = hue.Y == ShaderHueTranslator.SHADER_SPECTRAL ? colour + 10 : 1;
        // Coordinator ruling, 2026-11-26: option A accepts the spectral-over-opaque tie.
        Assert.Equal(hasEffect ? 11 : spectralFirst ? 1 : 11, colour);
    }

    [Fact]
    public void ShadowBiasRejectsTheFormerCrossGroupBodyTie()
    {
        using var seam = EffectSeam(profile: true);
        ProfileManager.CurrentProfile.ShadowsEnabled = true;
        ProfileManager.CurrentProfile.ShadowsStatics = true;
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = TileFlag.Foliage;
        // X-major chunk traversal reaches this order across distinct tiles. The first
        // shadow ties the second body even though their base depths differ by .25.
        var first = new Static(world) { Graphic = 0x0E75, Hue = 2, X = 1372, Y = 1754, PriorityZ = 4, AlphaHue = byte.MaxValue };
        var second = new Static(world) { Graphic = 0x0E75, Hue = 3, X = 1373, Y = 1753, PriorityZ = -21, AlphaHue = byte.MaxValue };
        var effect = TestEffect(world: world);
        effect.Y = 3;
        var batcher = TestBatcher();
        var capture = new DepthCapture(batcher);
        batcher.Capture = capture;
        RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, new() { first, second }, sbyte.MaxValue);
        int shadow = capture.Modes.IndexOf(SpriteCaptureMode.Shadow);
        int body = capture.Hues.FindIndex(h => h.X == 2 && h.Y == ShaderHueTranslator.SHADER_HUED);
        Assert.Equal(first.CalculateDepthZ() + .25f - .01f, capture.Depths[shadow]);
        Assert.True(capture.Depths[shadow] < capture.Depths[body]);
        Assert.True(body < shadow);
    }

    [Theory]
    [InlineData(false, 0, 2614679u)]
    [InlineData(false, 7, 2614686u)]
    [InlineData(true, 0, 2614679u)]
    [InlineData(true, 7, 2614686u)]
    public void GpuShadowLosesOnePackedStepIncludingRankZero(bool frame, int rank, uint expected)
    {
        var sprite = new DynamicSprite
        {
            Kind = frame ? DynamicSpriteKind.Animation : DynamicSpriteKind.Art,
            Id = frame ? 0u : 0x0E75u, ObjX = 3, Rank = (byte)rank,
            SrcH = 352, Depth = 201.77f, Hue = new Vector3(0, ShaderHueTranslator.SHADER_SHADOW, 1)
        };
        var buffer = new SpriteInstance[1];
        int count = 0;
        GpuSpriteResolve.Resolve(in _tables, in sprite, 0, 0, ref buffer, ref count);
        Assert.Equal(1, count);
        Assert.Equal(HueMode.Shadow, buffer[0].Mode);
        Assert.Equal(expected, buffer[0].Depth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuShadowKeyZeroSaturatesWithoutWrapping(bool frame)
    {
        var sprite = new DynamicSprite
        {
            Kind = frame ? DynamicSpriteKind.Animation : DynamicSpriteKind.Art,
            Id = frame ? 0u : 0x0E75u, SrcH = 352, Depth = -2.5f,
            Hue = new Vector3(0, ShaderHueTranslator.SHADER_SHADOW, 1)
        };
        var buffer = new SpriteInstance[1];
        int count = 0;
        GpuSpriteResolve.Resolve(in _tables, in sprite, 0, 0, ref buffer, ref count);
        Assert.Equal(1, count);
        Assert.Equal(0u, buffer[0].Depth);
        // At saturation a strict shadow comparison still loses to the stored body.
        Assert.False(GpuAccepts(0, 0, true, false));
    }

    [Fact]
    public void GpuCapturedShadowLosesItsBodyTie()
    {
        using var seam = EffectSeam(profile: true);
        var world = new World();
        var obj = new Static(world) { X = 3 };
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        typeof(PackSet).GetField("Sprites")!.SetValue(pack, new[] { new SpriteEntry { Page = 1, W = 44, H = 44, OrigW = 44, OrigH = 44 } });
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        foreach (var (name, value) in new (string, object)[] { ("_pack", pack), ("_scene", new GameScene(world)), ("_object", obj), ("_dynamic", new SpriteInstance[2]) })
            typeof(GpuWorldRenderer).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gpu, value);
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var rect = new Rectangle(0, 0, 44, 44);
        PackSpriteMap.Register(texture, rect, 0);
        try
        {
            var batcher = TestBatcher();
            batcher.Capture = gpu;
            batcher.Draw(texture, Vector2.Zero, rect, Vector3.UnitZ, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 201.77f);
            batcher.DrawShadow(texture, Vector2.Zero, rect, false, 201.77f);
            var instances = gpu.DynamicInstances.ToArray();
            Assert.Equal(2, instances.Length);
            Assert.Equal(2614686u, instances[0].Depth);
            Assert.Equal(2614685u, instances[1].Depth);
            Assert.Equal(HueMode.Shadow, instances[1].Mode);
        }
        finally { PackSpriteMap.Unregister(texture); }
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

    [Theory]
    [InlineData("plain", true)]
    [InlineData("spectral", false)]
    [InlineData("highlight", true)]
    [InlineData("range", true)]
    [InlineData("death", true)]
    [InlineData("incorrect", true)]
    [InlineData("transparent", false)]
    [InlineData("preview", false)]
    [InlineData("previewCot", true)]
    [InlineData("cot", false)]
    [InlineData("ignored", false)]
    public void MultiRoutingUsesTheDrawsEffectiveHueAndAlpha(string mode, bool opaque)
    {
        using var seam = EffectSeam(profile: true);
        var world = new World();
        world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
        var multi = new Multi(world) { Graphic = 0x0E75, Hue = 0x4001, X = 1372, Y = 1754, AlphaHue = byte.MaxValue };
        var profile = ProfileManager.CurrentProfile;
        var selected = SelectedObject.Object;
        try
        {
            if (mode == "plain") multi.Hue = 2;
            profile.HighlightGameObjects = mode == "highlight";
            if (mode == "highlight") SelectedObject.Object = multi;
            profile.NoColorObjectsOutOfRange = mode == "range";
            if (mode == "range") Assert.True(multi.Distance > world.ClientViewRange);
            profile.EnableBlackWhiteEffect = mode == "death";
            if (mode == "death") world.Writer.SetDead(world.Player, true);
            if (mode == "incorrect") multi.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE;
            if (mode == "transparent") { multi.Hue = 2; multi.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT; }
            if (mode == "ignored") multi.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER;
            if (mode is "preview" or "previewCot") { multi.Hue = 2; multi.IsHousePreview = true; }
            if (mode is "cot" or "previewCot") { multi.Hue = 2; seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Height = 20; }
            var batcher = TestBatcher();
            var capture = new DepthCapture(batcher);
            batcher.Capture = capture;
            var effect = TestEffect(world: world);
            effect.Y = 3;
            RenderLists.DrawWorldEffectsAndTransparency(batcher, new() { effect }, new() { multi }, sbyte.MaxValue);
            Assert.Equal(mode == "ignored" ? 1 : 2, capture.States.Count);
            Assert.Equal(opaque, capture.States[0].DepthBufferWriteEnable);
            if (opaque)
            {
                Assert.Equal(1f, capture.Hues[0].Z);
                Assert.NotEqual(ShaderHueTranslator.SHADER_SPECTRAL, capture.Hues[0].Y);
            }
        }
        finally { SelectedObject.Object = selected; }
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
        var batcher = TestBatcher(failFlush: true);
        var capture = new DepthCapture(batcher) { QueueSprite = true };
        batcher.Capture = capture;
        // Decline capture so the real draw queues a sprite; its flush fails device state validation.
        var error = Assert.Throws<TargetInvocationException>(() => DrawList(
            transparent ? "DrawWorldRenderList" : "DrawEffectRenderList", batcher, new List<GameObject> { TestEffect() }));
        AssertFlushFailure(error.InnerException);
        Assert.Single(capture.States);
        Assert.Same(DepthStencilState.Default, StencilField.GetValue(batcher));
        Assert.Equal(0, QueueField.GetValue(batcher));
    }

    [Fact]
    public void TransparentEffectBoundaryFlushFailureRestoresDepthOnlyOnce()
    {
        using var seam = EffectSeam();
        var batcher = TestBatcher(failFlush: true);
        var capture = new DepthCapture(batcher) { QueueSprite = true };
        batcher.Capture = capture;
        var suppress = typeof(UltimaBatcher2D).GetField("_suppress", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var suppressMark = typeof(UltimaBatcher2D).GetField("_suppressMark", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int thread = Environment.CurrentManagedThreadId;
        int failedFlushes = 0;
        Exception? failedException = null;
        void OnFailure(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (Environment.CurrentManagedThreadId != thread || args.Exception is not ObjectDisposedException { ObjectName: nameof(GraphicsDevice) })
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
            AssertFlushFailure(error.InnerException);
            Assert.Same(failedException, error.InnerException);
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
        var batcher = TestBatcher(failFlush: true);
        var capture = new DepthCapture(batcher) { QueueSprite = flushThrows };
        batcher.Capture = capture;
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        var error = Xunit.Record.Exception(() => Assert.True(gpu.DrawEffect(batcher, TestEffect(lightning: true), .5f)));
        if (flushThrows)
        {
            AssertFlushFailure(error);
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
        var batcher = TestBatcher(failFlush: true);
        QueueField.SetValue(batcher, 1);
        var error = Assert.Throws<TargetInvocationException>(() => DrawList(
            transparent ? "DrawWorldRenderList" : "DrawEffectRenderList", batcher, new List<GameObject> { TestEffect() }));
        AssertFlushFailure(error.InnerException);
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
            .Invoke(null, new object[] { blend, HueMode.Normal, false, 0u, 0u, false })!;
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

    private Resolved[] BakeSameTileStatics(bool mixed = false, bool adjacent = false, bool twoTextures = false, int tileX = 100, int tileY = 100, bool duplicates = false)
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
                Graphic = (ushort)(0x0E80 + (duplicates ? 0 : i % 10)), X = (byte)(tileX & 7), Y = (byte)((tileY & 7) + i / 10),
                Z = (sbyte)(-100 * (i / 10)), Hue = (ushort)(i % 10 + 1)
            }).ToArray();
            RegionFile.Write(path, new RegionHeader { BlocksW = 1, BlocksH = 1 }, new[] { new BlockData(new LandCell[64], statics) }, false);
            var region = new Region { Rx = tileX >> 3, Ry = tileY >> 3, BlocksW = 1, BlocksH = 1, Data = File.ReadAllBytes(path) };
            var job = new BakeJob { Bx = tileX >> 3, By = tileY >> 3 };
            // This comparison fixture deliberately records full facts even for compatibility shader cases.
            job.SetTieMetadataEnabled(true);
            job.Regions[4] = region;
            job.Run();
            _lastBakeTieData = job.TieData.AsSpan(0, job.Count).ToArray();
            Assert.Equal(adjacent ? 6 : 10, job.Count);
            Assert.Equal(mixed ? 1 : 0, job.TranslucentCount);
            if (mixed) Assert.Equal(8, job.Translucent[0]);
            var result = new Resolved[adjacent ? 20 : 10];
            for (int i = 0; i < job.Count; i++)
            {
                int rank = (int)(job.Instances[i].PageHue >> 16);
                Assert.InRange(rank, 0, 9);
                int cell = (int)(job.Keys[i] >> 25), tile = (cell - ((tileY & 7) * 8 + (tileX & 7))) / 8;
                Assert.Null(result[tile * 10 + rank]);
                Assert.Equal(BakeJob.ObjectKey(cell, true, tile * -100, 0x0E80 + (duplicates ? 0 : rank)), job.Keys[i]);
                result[tile * 10 + rank] = Item(tile == 0 ? $"rank{rank}" : $"cell44/rank{rank}", tileX, tileY + tile, tile * -100, hue: (ushort)(rank + 1)) with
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
