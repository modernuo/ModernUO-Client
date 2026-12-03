#if CUO_DEVTOOLS
#pragma warning disable xUnit1013 // Public entry points are invoked by the isolated reflection probe.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.OrderDiagnostics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Replay;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public class OrderLogicalObservationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NearBandRuleExplainsAWholeThreeStripMobilePair(bool enabled) => ReplayCpuProbe.Run(
        typeof(OrderLogicalObservationTests), enabled ? nameof(StripOnProbe) : nameof(StripOffProbe),
        ("CUO_ORDER_CHECK", "1"), ("CUO_MOBILE_STRIP_ORDER", enabled ? "1" : "0"));

    public static void StripOnProbe() => StripProbe(true);
    public static void StripOffProbe() => StripProbe(false);
    private static void StripProbe(bool enabled)
    {
        DepthModel.OverrideForTests = false;
        var world = new World();
        var gpu = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        var a = new Mobile(world, 1) { X = 100, Y = 100, FrameCache = new MobileFrameCache() };
        var b = new Mobile(world, 2) { X = 101, Y = 100, FrameCache = new MobileFrameCache() };
        a.FrameCache.Count = 3; a.FrameCache.Strip = true; a.FrameCache.EmitValid = true;
        a.FrameCache.Entries[0] = new() { Kind = 1, Add = 0 };
        a.FrameCache.Entries[1] = new() { Kind = 1, Add = .75f };
        a.FrameCache.Entries[2] = new() { Kind = 1, Add = 2 };
        b.FrameCache.Count = 1; b.FrameCache.EmitValid = true;
        b.FrameCache.Entries[0] = new() { Kind = 1, Add = 0 };
        float da = a.CalculateDepthZ(), db = b.CalculateDepthZ();
        OrderLogicalFrameCheck.Begin(world, [], 0, 0, gpu, 0, false, 100, 100, false);
        try
        {
            OrderLogicalFrameCheck.ReferenceLists([a, b], [], [], []);
            OrderLogicalFrameCheck.GpuObject(a, [Sprite(da + 1), Sprite(da + 1.75f), Sprite(da + 3)], 0, 0, false, 0, da);
            OrderLogicalFrameCheck.GpuObject(b, [Sprite(db + 1)], 0, 0, false, 3, db);
            var scene = Scene();
            scene.ApplyGpuSubmission(4, 4, 100, 0, new Dictionary<uint, TieDraw>(), false);
            scene.Analyze(0, false, enabled ? OrderAllowance.MobileStrip : 0);
            Assert.Equal(1, scene.Counts[(int)OrderCategory.EquipmentLayers].SplitCpu);
            Assert.Equal(enabled ? 1 : 0, scene.Counts[(int)OrderCategory.EquipmentLayers].Allowed);
        }
        finally { OrderLogicalFrameCheck.Abort(); }
    }

    [Fact]
    public void SubmittedExplicitPrimaryIsIndependentOfTheCapturedInstance()
    {
        var scene = new OrderLogicalScene();
        var bounds = new Rectangle(0, 0, 30, 30);
        scene.Add(new(1, 1), 4, default, new(bounds, 200, TieDepth.Encode(19950, 0, 0, true), new(4, 0, 0, 0), 0, GpuSource: 0));
        scene.Add(new(1, 2), 4, default, new(bounds, 201, TieDepth.Encode(20050, 0, 0, true), new(4, 0, 0, 1), 0, GpuSource: 1));
        var submitted = new Dictionary<uint, TieDraw> { [101] = new(101, 20150, 1, 1), [100] = new(100, 20050, 2, 2) };
        Assert.Equal(0, scene.ApplyGpuSubmission(2, 2, 100, 0, submitted, true));
        Assert.True(OrderLogicalRules.Evaluate(scene.Parts.Slice(0, 1), scene.Parts.Slice(1, 1), 0x80000000, true, 0).Parity);
    }

    [Fact]
    public void UnsubmittedGpuReceiptAbortsWithoutExaminingClearedRendererState() => ReplayCpuProbe.Run(
        typeof(OrderLogicalObservationTests), nameof(ReceiptProbe), ("CUO_ORDER_CHECK", "1"));

    public static void ReceiptProbe()
    {
        DepthModel.OverrideForTests = false;
        var world = new World();
        var gpu = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        OrderLogicalFrameCheck.Begin(world, [], 0, 0, gpu, 0, false, 100, 100, false);
        var scene = Scene();
        OrderLogicalFrameCheck.ReadyGpu(3, true);
        Assert.NotNull(gpu.OrderCheckSubmission);
        gpu.OrderCheckSubmission(gpu, false);
        Assert.Null(gpu.OrderCheckSubmission);
        Assert.Equal(0, scene.PartCount);
        Assert.Equal(0, scene.Counts[(int)OrderCategory.ItemStacks].Pairs);
    }

    [Fact]
    public void GpuEffectIsAnObservedPartnerOfAnItemStack() => ReplayCpuProbe.Run(
        typeof(OrderLogicalObservationTests), nameof(EffectProbe), ("CUO_ORDER_CHECK", "1"));

    public static void EffectProbe()
    {
        DepthModel.OverrideForTests = false;
        var world = new World();
        var gpu = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        var a = Item.Create(world, 0x40000001); var b = Item.Create(world, 0x40000002);
        var effect = new FixedEffect(world, null, 100, 0, 1000, 1);
        OrderLogicalFrameCheck.Begin(world, [], 0, 0, gpu, 0, false, 100, 100, false);
        try
        {
            OrderLogicalFrameCheck.ReferenceLists([a, b], [], [effect], []);
            OrderLogicalFrameCheck.GpuObject(a, [Sprite(200)], 0, 0, false, 0, 199.5f);
            OrderLogicalFrameCheck.GpuObject(b, [Sprite(202)], 0, 0, false, 1, 201.5f);
            var answer = new EffectOrderResult(201, EffectMobileOrder.Key(201, 0, 7), EffectOrderDecision.Unchanged);
            OrderLogicalFrameCheck.EffectReference(true, new(0, 0, 30, 30), answer, answer, false);
            OrderLogicalFrameCheck.GpuEffect(effect, [Sprite(201)], 2, false);
            var scene = Scene();
            Assert.Equal(3, scene.PartCount);
            scene.ApplyGpuSubmission(3, 3, 100, 0, new Dictionary<uint, TieDraw>(), false);
            scene.Analyze(0, false, 0);
            Assert.Equal(1, scene.Counts[(int)OrderCategory.ItemStacks].SplitCpu);
            Assert.Equal(1, scene.Counts[(int)OrderCategory.ItemStacks].SplitGpu);
        }
        finally { OrderLogicalFrameCheck.Abort(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealCapEvidenceAllowsOnlyTheMatchingScenerySource(bool enabled) => ReplayCpuProbe.Run(
        typeof(OrderLogicalObservationTests), enabled ? nameof(CapOnProbe) : nameof(CapOffProbe),
        ("CUO_ORDER_CHECK", "1"), ("CUO_MOBILE_WALL_ORDER", enabled ? "1" : "0"));

    public static void CapOnProbe() => CapProbe(true);
    public static void CapOffProbe() => CapProbe(false);

    private static void CapProbe(bool enabled)
    {
        DepthModel.OverrideForTests = false;
        var world = new World();
        var gpu = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        var mobile = new Mobile(world, 1) { FrameCache = new MobileFrameCache() };
        mobile.FrameCache.Count = 2;
        mobile.FrameCache.Entries[0] = new() { Kind = 1, Add = 0 };
        mobile.FrameCache.Entries[1] = new() { Kind = 1, Add = -1.01f };
        mobile.FrameCache.Wall = new MobileWallOrder.Scan { Active = true, Count = 1 };
        mobile.FrameCache.Wall.Walls[0] = new() { D = 19850, Graphic = 100, X = 1, Y = 0, Z = 0 };
        var scenery = new Static(world) { Graphic = 100, X = 1 };
        OrderLogicalFrameCheck.Begin(world, [], 0, 0, gpu, 0, false, 100, 100, false);
        try
        {
            OrderLogicalFrameCheck.ReferenceLists([mobile, scenery], [], [], []);
            OrderLogicalFrameCheck.GpuObject(mobile, [Sprite(200), Sprite(198.99f)], 0, 0, false, 0, 199);
            OrderLogicalFrameCheck.GpuObject(scenery, [Sprite(199)], 0, 0, false, 2, 198.5f);
            var scene = Scene();
            scene.ApplyGpuSubmission(3, 3, 100, 0, new Dictionary<uint, TieDraw>(), false);
            scene.Analyze(0, false, enabled ? OrderAllowance.MobileWall : 0);
            Assert.Equal(1, scene.Counts[(int)OrderCategory.EquipmentLayers].SplitCpu);
            Assert.Equal(enabled ? 1 : 0, scene.Counts[(int)OrderCategory.EquipmentLayers].Allowed);
            Assert.Equal(enabled ? OrderAllowance.MobileWall : OrderAllowance.None, scene.LastFlag.Rule);
        }
        finally { OrderLogicalFrameCheck.Abort(); }
    }

    [Fact]
    public void GpuPrimaryCorruptionIsCaughtAgainstIndependentMobileRecipe() => ReplayCpuProbe.Run(
        typeof(OrderLogicalObservationTests), nameof(GpuProbe), ("CUO_ORDER_CHECK", "1"));

    public static void GpuProbe()
    {
        DepthModel.OverrideForTests = false;
        var world = new World();
        var gpu = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        var mobile = new Mobile(world, 1) { FrameCache = new MobileFrameCache() };
        mobile.FrameCache.Count = 2;
        mobile.FrameCache.Entries[0] = new() { Kind = 1, Add = 0 };
        mobile.FrameCache.Entries[1] = new() { Kind = 1, Add = 2 };
        var item = Item.Create(world, 0x40000001);
        OrderLogicalFrameCheck.Begin(world, [], 0, 0, gpu, 0, false, 100, 100, false);
        try
        {
            OrderLogicalFrameCheck.ReferenceLists([mobile, item], [], [], []);
            SpriteInstance[] pieces = [Sprite(250), Sprite(202)]; // CPU recipe remains 200/202.
            OrderLogicalFrameCheck.GpuObject(mobile, pieces, 0, 0, false, 0, 199);
            OrderLogicalFrameCheck.GpuObject(item, [Sprite(201)], 0, 0, false, 2, 200.5f);
            var scene = Scene();
            Assert.Equal(200, scene.Parts[0].CpuDepth);
            Assert.Equal(202, scene.Parts[1].CpuDepth);
            Assert.Equal(0, scene.ApplyGpuSubmission(3, 3, 100, 0, new Dictionary<uint, TieDraw>(), false));
            scene.Analyze(0, false, 0);
            ref readonly var counts = ref scene.Counts[(int)OrderCategory.EquipmentLayers];
            Assert.Equal(1, counts.SplitCpu);
            Assert.Equal(0, counts.SplitGpu);
            Assert.Equal(1, counts.Parity);
        }
        finally { OrderLogicalFrameCheck.Abort(); }
    }

    [Fact]
    public void CompatibilitySubmissionReversesDynamicsAndRetainsBakedFirstWriter()
    {
        var scene = new OrderLogicalScene();
        var bounds = new Rectangle(0, 0, 30, 30);
        uint key = TieDepth.Encode(20050, 0, 6, false);
        scene.Add(new(1, 1), 4, default, new(bounds, 201, key, new(4, 0, 0, 0), 999, GpuSource: 0));
        scene.Add(new(1, 2), 4, default, new(bounds, 201, key, new(4, 0, 0, 1), 999, GpuSource: 1));
        scene.Add(new(1, 3), 2, default, new(bounds, 201, key, new(3, 0, 0, 0), 0, GpuSource: 5, Baked: true));
        Assert.Equal(0, scene.ApplyGpuSubmission(2, 2, 100, 10, new Dictionary<uint, TieDraw>(), false));
        Assert.Equal(11, scene.Parts[0].GpuSequence);
        Assert.Equal(10, scene.Parts[1].GpuSequence);
        Assert.Equal(0, scene.Parts[2].GpuSequence);
        Assert.False(OrderLogicalRules.Evaluate(scene.Parts.Slice(0, 1), scene.Parts.Slice(1, 1), 0, false, 0).Parity);
        Assert.True(OrderLogicalRules.Evaluate(scene.Parts.Slice(0, 1), scene.Parts.Slice(2, 1), 0, false, 0).Parity);
        Assert.Equal(1, scene.ApplyGpuSubmission(2, 1, 100, 10, new Dictionary<uint, TieDraw>(), false));
        Assert.False(scene.Parts[0].Comparable); // The oldest capture was truncated, not submitted.
    }

    [Fact]
    public void LegacyObserverForwardsWithoutConsumingAndBalancesNestedHooks() => ReplayCpuProbe.Run(
        typeof(OrderLogicalObservationTests), nameof(LegacyProbe), ("CUO_ORDER_CHECK", "1"));

    public static void LegacyProbe()
    {
        DepthModel.OverrideForTests = false;
        var world = new World(); var mobile = new Mobile(world, 1);
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        var previous = new Observer(); batcher.Capture = previous;
        OrderLogicalFrameCheck.Begin(world, [], 0, 0, null, 0, false, 100, 100, false);
        try
        {
            OrderLogicalFrameCheck.ReferenceLists([mobile], [], [], []);
            OrderLogicalFrameCheck.EnterLegacy(batcher, mobile);
            var capture = batcher.Capture;
            Assert.IsAssignableFrom<IReadOnlySpriteCapture>(capture);
            OrderLogicalFrameCheck.EnterLegacy(batcher, mobile);
            Assert.False(capture.Draw(null, Vector2.Zero, new(0, 0, 30, 30), Vector3.One, false, false, 201, SpriteCaptureMode.Normal));
            Assert.False(capture.DrawSitted(null, Vector2.Zero, new(0, 0, 30, 30), Vector3.One, new(0, 0, .5f), false, 201));
            Assert.False(capture.Draw(null, Vector2.Zero, new(0, 0, 30, 30), new(0, ShaderHueTranslator.SHADER_SPECTRAL, 1), false, false, 201, SpriteCaptureMode.Normal));
            OrderLogicalFrameCheck.ExitLegacy(batcher);
            Assert.Same(capture, batcher.Capture);
            OrderLogicalFrameCheck.ExitLegacy(batcher);
            Assert.Same(previous, batcher.Capture);
            Assert.Equal(2, previous.Draws);
            Assert.Equal(3, Scene().PartCount);
            Assert.False(Scene().Parts[1].Opaque);
            Assert.False(Scene().Parts[2].Opaque);
        }
        finally { OrderLogicalFrameCheck.Abort(); }
    }

    private static SpriteInstance Sprite(float depth) => new()
    {
        Whf = SpriteInstance.PackWhf(30, 30, 0),
        Depth = TieDepth.Encode((int)(depth * 100) - 50, 0, 7, false)
    };

    private static OrderLogicalScene Scene()
    {
        object state = typeof(OrderLogicalFrameCheck).GetField("_state", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        return (OrderLogicalScene)state.GetType().GetField("Scene", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(state);
    }

    private sealed class Observer : IReadOnlySpriteCapture
    {
        internal int Draws;
        public bool Draw(Texture2D t, Vector2 p, Rectangle s, Vector3 h, bool f, bool scaled, float d, SpriteCaptureMode mode) { Draws++; return false; }
        public bool DrawRotated(Texture2D t, Vector2 p, Rectangle s, Vector3 h, float r, float d) => false;
        public bool DrawSitted(Texture2D t, Vector2 p, Rectangle s, Vector3 m, Vector3 h, bool f, float d) => false;
    }
}
#endif
