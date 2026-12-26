#if CUO_DEVTOOLS
#pragma warning disable xUnit1013 // Isolated probe entry points.
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.OrderDiagnostics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Replay;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("CachePool")] // one test reads the global log
public class OrderLogicalFixTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static T Get<T>(object obj, string name) => (T)obj.GetType().GetField(name, Fields).GetValue(obj);
    private static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Fields).SetValue(obj, value);
    private static void StaticSet(string name, object value) => typeof(OrderLogicalFrameCheck).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, value);
    private static object State => typeof(OrderLogicalFrameCheck).GetField("_state", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
    private static OrderLogicalScene Scene => Get<OrderLogicalScene>(State, "Scene");
    private static void Begin(World world, List<Chunk> chunks, WorldRenderer gpu = null)
    {
        StaticSet("_nextSample", 0L);
        StaticSet("_nextLogicalSummary", long.MaxValue);
        DepthModel.OverrideForTests = false;
        OrderLogicalFrameCheck.Begin(world, chunks, 0, 0, gpu, 0, false, 100, 100, false);
        Assert.NotNull(State);
    }
    private static OrderPart Part(float depth, int seq = 0) => new(new(100, 100, 30, 30), depth,
        TieDepth.Encode((int)(depth * 100) - 50, 0, 7, false), new(4, 0, 0, seq), -seq);
    private static SpriteInstance Sprite(float depth) => new() { X = 100, Y = 100,
        Whf = SpriteInstance.PackWhf(30, 30, 0), Depth = TieDepth.Encode((int)(depth * 100) - 50, 0, 7, false) };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IntraUnitStackAndMobilePartsCatchReversedOrder(bool mobile, bool explicitTie)
    {
        var scene = new OrderLogicalScene();
        var id = new OrderIdentity(6, 1);
        int sourceCategory = mobile ? 0 : 2, category = mobile ? 3 : 2;
        var a = Part(201, 0); var b = Part(201, 1);
        if (explicitTie)
        {
            a = a with { GpuKey = TieDepth.Encode(20050, 0, 0, true), GpuOrder = 2 };
            b = b with { GpuKey = TieDepth.Encode(20050, 0, 0, true), GpuOrder = 1 };
        }
        else { a = a with { GpuSequence = 0 }; b = b with { GpuSequence = 1 }; }
        scene.Add(id, 1 << sourceCategory, default, a);
        scene.Add(id, 1 << sourceCategory, default, b);
        scene.Analyze(explicitTie ? 0x80000000 : 0, explicitTie, 0);
        Assert.Equal(1, scene.Counts[category].IntraComplete);
        Assert.Equal(1, scene.Counts[category].IntraParity);
        Assert.Equal(id, scene.FlagIdentityA);
        Assert.Equal(id, scene.FlagIdentityB);
        Assert.Equal(0, scene.Counts[category].Pairs);
        scene.Clear(); Array.Clear(scene.Counts);
        scene.Add(id, 1 << sourceCategory, default, a);
        scene.Add(id, 1 << sourceCategory, default, explicitTie ? b with { GpuOrder = 3 } : b with { GpuSequence = -1 });
        scene.Analyze(explicitTie ? 0x80000000 : 0, explicitTie, 0);
        Assert.Equal(1, scene.Counts[category].IntraComplete);
        Assert.Equal(0, scene.Counts[category].IntraParity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndChecksCollectedMobileLayerOrderAgainstItsCpuRecipe(bool reverse) => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), reverse ? nameof(MobileReverseProbe) : nameof(MobileForwardProbe), ("CUO_ORDER_CHECK", "1"));
    public static void MobileForwardProbe() => MobileEnd(false);
    public static void MobileReverseProbe() => MobileEnd(true);
    private static void MobileEnd(bool reverse)
    {
        var world = new World(); var gpu = Gpu();
        var mobile = new Mobile(world, 1) { FrameCache = new MobileFrameCache() };
        mobile.FrameCache.Count = 2;
        mobile.FrameCache.Entries[0] = new() { Kind = 1 };
        mobile.FrameCache.Entries[1] = new() { Kind = 1, Add = 1 };
        Begin(world, [], gpu); var scene = Scene;
        OrderLogicalFrameCheck.ReferenceLists([], [mobile], [], []);
        OrderLogicalFrameCheck.GpuObject(mobile, [Sprite(reverse ? 202 : 201), Sprite(reverse ? 201 : 202)], 0, 0, false, 0, 200);
        gpu.DynamicDrawn = 2;
        OrderLogicalFrameCheck.End(captured: 2);
        Assert.Equal(1, scene.Counts[3].IntraComplete);
        Assert.Equal(reverse ? 1 : 0, scene.Counts[3].IntraParity);
        Assert.Equal(0, scene.Counts[3].Pairs);
        Assert.Equal(0, scene.Counts[0].Pairs);
    }

    [Fact]
    public void UnknownDisjointPartDoesNotMakeOverlappingEvidenceIncomplete()
    {
        var a = Part(200); var b = Part(201);
        var invisible = Part(202) with { Bounds = new(0, 0, 10, 10), GpuKey = a.GpuKey, Comparable = false };
        var result = OrderLogicalRules.Evaluate([a, invisible], [b], 0, false, 0);
        Assert.Equal(OrderVerdict.Uniform, result.Cpu);
        Assert.Equal(OrderVerdict.Uniform, result.Gpu);
        Assert.False(result.Parity);
        Assert.False(result.Incomplete);
        var scene = new OrderLogicalScene();
        scene.Add(new(6, 1), 1, default, a); scene.Add(new(6, 1), 1, default, invisible);
        scene.Analyze(0, false, 0);
        Assert.Equal(0, scene.Counts[3].IntraPairs);
    }

    [Fact]
    public void ComparableDisjointPartCannotCreateInvisibleParityInsideIntersectingUnionBounds()
    {
        var a = Part(200); var b = Part(201);
        var invisible = Part(202) with { Bounds = new(0, 0, 10, 10), GpuKey = a.GpuKey };
        Assert.True(invisible.Comparable);
        Assert.True(Rectangle.Union(a.Bounds, invisible.Bounds).Intersects(b.Bounds));
        Assert.True(OrderLogicalRules.Evaluate([invisible with { Bounds = a.Bounds }], [b], 0, false, 0).Parity);
        var result = OrderLogicalRules.Evaluate([a, invisible], [b], 0, false, 0);
        Assert.False(result.Parity);
        Assert.Equal(OrderVerdict.Uniform, result.Cpu);
        Assert.Equal(OrderVerdict.Uniform, result.Gpu);
        Assert.False(result.Incomplete);
    }

    [Theory]
    [InlineData(false, false, 1, 0)]
    [InlineData(true, true, 1, 2)]
    [InlineData(true, false, 0, 1)]
    public void PartialSplitProbeTablePreservesWitnessedFailures(bool unknown, bool separate, int complete, int incomplete)
    {
        var scene = new OrderLogicalScene();
        scene.Add(new(6, 1), 2, default, Part(200));
        scene.Add(new(6, 1), 2, default, Part(202));
        scene.Add(new(6, 2), 2, default, Part(201));
        if (unknown) scene.Add(new(6, separate ? 3u : 1u), 2, default, Part(203) with { Comparable = false });
        scene.Analyze(0, false, 0);
        var c = scene.Counts[1];
        Assert.Equal(1, c.SplitCpu); Assert.Equal(1, c.SplitGpu);
        Assert.Equal(1, c.UnexpectedCpu); Assert.Equal(1, c.UnexpectedGpu);
        Assert.Equal(complete, c.CompletePairs); Assert.Equal(incomplete, c.Incomplete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialExternalPairPreservesWitnessedParity(bool truncated)
    {
        var scene = new OrderLogicalScene();
        scene.Add(new(6, 1), 2, default, Part(200) with { GpuKey = Part(202).GpuKey });
        scene.Add(new(6, 2), 2, default, Part(201));
        if (truncated) scene.MarkIncomplete(new(6, 1));
        else scene.Add(new(6, 1), 2, default, Part(203) with { Comparable = false });
        scene.Analyze(0, false, 0);
        Assert.Equal(1, scene.Counts[1].Parity);
        Assert.Equal(0, scene.Counts[1].CompletePairs);
        Assert.Equal(1, scene.Counts[1].Incomplete);
    }

    [Fact]
    public void TruncatedUnitPreservesKnownIntraParity()
    {
        var scene = new OrderLogicalScene();
        scene.Add(new(6, 1), 4, default, Part(201, 0) with { GpuSequence = 0 });
        scene.Add(new(6, 1), 4, default, Part(201, 1) with { GpuSequence = 1 });
        scene.MarkIncomplete(new(6, 1));
        scene.Analyze(0, false, 0);
        Assert.Equal(1, scene.Counts[2].IntraParity);
        Assert.Equal(0, scene.Counts[2].IntraComplete);
        Assert.Equal(1, scene.Counts[2].IntraIncomplete);
    }

    [Fact]
    public void EndReportsPartialWitnessesInWindowDeltas() => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), nameof(PartialWindowProbe), ("CUO_ORDER_CHECK", "1"));

    public static void PartialWindowProbe()
    {
        using var output = new System.IO.StringWriter();
        var original = Console.Out;
        ClassicUO.Utility.Logging.Log.Start(ClassicUO.Utility.Logging.LogTypes.Info);
        Console.SetOut(output);
        try
        {
            var world = new World();
            for (int sample = 0; sample < 2; sample++)
            {
                Begin(world, []); var scene = Scene;
                scene.Add(new(6, 1), 2, default, Part(200));
                scene.Add(new(6, 1), 2, default, Part(202));
                scene.Add(new(6, 1), 2, default, Part(203) with { GpuKey = Part(200).GpuKey });
                scene.Add(new(6, 1), 2, default, Part(203) with { Comparable = false });
                scene.Add(new(6, 2), 2, default, Part(201));
                scene.Add(new(6, 3), 4, default, Part(201, 0) with { GpuSequence = 0, Bounds = new(300, 300, 30, 30) });
                scene.Add(new(6, 3), 4, default, Part(201, 1) with { GpuSequence = 1, Bounds = new(300, 300, 30, 30) });
                scene.MarkIncomplete(new(6, 3));
                StaticSet("_nextLogicalSummary", 0L);
                OrderLogicalFrameCheck.End();
                Assert.Equal(sample + 1, scene.ReportedCounts[1].UnexpectedCpu);
                Assert.Equal(sample + 1, scene.ReportedCounts[1].UnexpectedGpu);
                Assert.Equal(sample + 1, scene.ReportedCounts[1].Parity);
                Assert.Equal(sample + 1, scene.ReportedCounts[2].IntraParity);
            }
        }
        finally
        {
            ClassicUO.Utility.Logging.Log.Flush();
            Console.SetOut(original);
            ClassicUO.Utility.Logging.Log.Stop();
            OrderLogicalFrameCheck.Abort();
        }
        var lines = output.ToString().Split('\n');
        var external = lines.Where(line => line.Contains("category=MultiTileStatics ")).ToArray();
        Assert.Equal(2, external.Length);
        Assert.All(external, line =>
        {
            Assert.Contains("window_unexpected_cpu=1 ", line);
            Assert.Contains("window_unexpected_gpu=1 ", line);
            Assert.Contains("window_parity=1 ", line);
            Assert.Contains("window_complete_pairs=0 ", line);
        });
        var intra = lines.Where(line => line.Contains("category=ItemStacks ")).ToArray();
        Assert.Equal(2, intra.Length);
        Assert.All(intra, line => Assert.Contains("window_intra_parity=1 ", line));
    }

    [Fact]
    public void IncompleteUnitAffectsItsOwnPairsWhileOtherPairsRemainUsable()
    {
        var scene = new OrderLogicalScene();
        scene.Add(new(6, 1), 2, default, Part(200));
        scene.Add(new(6, 2), 2, default, Part(201));
        scene.Add(new(6, 3), 2, default, Part(202));
        scene.MarkIncomplete(new(6, 1));
        scene.Analyze(0, false, 0);
        Assert.Equal(3, scene.Counts[1].Pairs);
        Assert.Equal(1, scene.Counts[1].CompletePairs);
        Assert.Equal(2, scene.Counts[1].Incomplete);
        Assert.Equal(0, scene.Counts[1].UnexpectedCpu);
        Assert.Equal(0, scene.Counts[1].UnexpectedGpu);
    }

    [Fact]
    public void JoiningPartlessUnitDoesNotStretchBoundsToScreenOrigin()
    {
        var scene = new OrderLogicalScene();
        for (int i = 0; i < OrderLogicalScene.MaxParts - 1; i++) scene.Add(new(5, 1), 2, default, Part(200));
        scene.Add(new(6, 3), 0, default, Part(201) with { Bounds = new(0, 0, 5, 5) });
        scene.Add(new(5, 2), 2, default, Part(202)); // node admitted, part rejected
        scene.Join(new(5, 1), new(5, 2));
        scene.Analyze(0, false, 0);
        Assert.Equal(0, scene.Counts[1].Pairs);
        Assert.Equal(1, scene.DroppedParts);
    }

    [Fact]
    public void LegacySummaryScopeIsExplicitlyTieOnly()
    {
        Assert.Equal("tie-only", OrderLogicalFrameCheck.ParityScope(false));
        Assert.Equal("cross-renderer", OrderLogicalFrameCheck.ParityScope(true));
    }

    [Fact]
    public void ObservationHooksDoNotAddExceptionRegionsToLegacyDrawMethods()
    {
        foreach (var method in typeof(LegacySpriteSink).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name == "Draw"))
            Assert.Empty(method.GetMethodBody().ExceptionHandlingClauses);
        foreach (var method in typeof(EffectSpriteSink).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name == "DrawLegacy"))
            Assert.Empty(method.GetMethodBody().ExceptionHandlingClauses);
        Assert.Empty(typeof(Static).GetMethod("DrawParts", Fields).GetMethodBody().ExceptionHandlingClauses);
    }

    [Theory]
    [InlineData("house")]
    [InlineData("boat")]
    [InlineData("wall")]
    [InlineData("stack")]
    public void LegalSceneryReportsZeroUnexpectedSplits(string scene) => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), scene switch { "house" => nameof(HouseProbe), "boat" => nameof(BoatProbe),
            "wall" => nameof(WallProbe), _ => nameof(StackProbe) }, ("CUO_ORDER_CHECK", "1"));
    public static void HouseProbe() => LegalProbe("house");
    public static void BoatProbe() => LegalProbe("boat");
    public static void WallProbe() => LegalProbe("wall");
    public static void StackProbe() => LegalProbe("stack");
    private static void LegalProbe(string kind)
    {
        LegalScene(kind, false);
        LegalScene(kind, true);
    }
    private static void LegalScene(string kind, bool device)
    {
        var world = new World(); var gpu = device ? Gpu() : null;
        var mobile = new Mobile(world, 1) { X = 2, FrameCache = new MobileFrameCache() };
        mobile.FrameCache.Count = 1; mobile.FrameCache.Entries[0] = new() { Kind = 1 };
        GameObject a, b;
        if (kind is "house" or "boat")
        {
            var house = new House(world, 0x40000001, 0, false);
            var first = new Multi(world) { X = 1, IsMovable = kind == "boat" };
            var last = new Multi(world) { X = 3, IsMovable = kind == "boat" };
            house.Components.Add(first); house.Components.Add(last); world.HouseManager.Add(house.Serial, house);
            a = first; b = last;
        }
        else if (kind == "wall") { a = new Static(world) { X = 1 }; b = new Static(world) { X = 2 }; }
        else { a = Item.Create(world, 0x40000001); b = Item.Create(world, 0x40000002); b.Z = 20; }
        Begin(world, [], gpu);
        var scene = Scene;
        OrderLogicalFrameCheck.ReferenceLists([a, b, mobile], [], [], []);
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        void Observe(GameObject obj, float depth, int source, float cpuBase)
        {
            if (device)
            {
                var sprite = Sprite(depth);
                sprite.Depth = TieDepth.Encode((int)(depth * 100) - 50, obj.X, obj is Mobile ? 7 : obj is Item ? 6 : 0, false);
                OrderLogicalFrameCheck.GpuObject(obj, [sprite], 0, 0, false, source, cpuBase);
            }
            else
            {
                OrderLogicalFrameCheck.EnterLegacy(batcher, obj);
                batcher.Capture.Draw(null, new(100, 100), new(0, 0, 30, 30), Vector3.One, false, false, depth, SpriteCaptureMode.Normal);
                OrderLogicalFrameCheck.ExitLegacy(batcher);
            }
        }
        Observe(a, 200, 0, 199.5f); Observe(b, 202, 1, 201.5f); Observe(mobile, 201, 2, 200);
        if (kind == "stack") Observe(new Static(world) { AlphaHue = 255 }, 201, 3, 200.5f);
        if (device) gpu.DynamicDrawn = scene.PartCount;
        OrderLogicalFrameCheck.End(captured: scene.PartCount);
        Assert.Contains(scene.Counts, c => c.CompletePairs > 0);
        foreach (var c in scene.Counts) { Assert.Equal(0, c.UnexpectedCpu); Assert.Equal(0, c.UnexpectedGpu); Assert.Equal(0, c.Parity); }
        if (device) Assert.Null(gpu.OrderCheckSubmission);
        Assert.Equal(0, scene.Counts[3].IntraPairs); // body-only subjects are not equipment evidence
    }

    [Fact]
    public void AbortAndNextBeginRestoreCaptureAndClearStaleEffectsAndExitAcceptsNull() => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), nameof(RecoveryProbe), ("CUO_ORDER_CHECK", "1"));
    public static void RecoveryProbe()
    {
        var world = new World(); var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        var effect = new FixedEffect(world, null, 100, 0, 1000, 1);
        Begin(world, []);
        var answer = new EffectOrderResult(201, EffectMobileOrder.Key(201, 0, 7), EffectOrderDecision.Unchanged);
        OrderLogicalFrameCheck.EffectReference(false, new(500, 500, 20, 20), answer, answer, false);
        OrderLogicalFrameCheck.EnterLegacy(batcher, effect);
        batcher.Capture.Draw(null, Vector2.Zero, new(0, 0, 30, 30), Vector3.One, false, false, 201, SpriteCaptureMode.Normal);
        OrderLogicalFrameCheck.ExitLegacy(batcher);
        Assert.False(Get<bool>(State, "EffectValid"));
        OrderLogicalFrameCheck.EnterLegacy(batcher, effect);
        batcher.Capture.Draw(null, Vector2.Zero, new(0, 0, 30, 30), Vector3.One, false, false, 201, SpriteCaptureMode.Normal);
        Assert.False(Scene.Parts[1].Comparable);
        Assert.Equal(new Rectangle(0, 0, 30, 30), Scene.Parts[1].Bounds);
        // Simulate an exception skipping ExitLegacy with a fresh effect reference.
        OrderLogicalFrameCheck.EffectReference(false, new(500, 500, 20, 20), answer, answer, false);
        Begin(world, []);
        Assert.Null(batcher.Capture);
        Assert.False(Get<bool>(State, "EffectValid"));
        OrderLogicalFrameCheck.EnterLegacy(batcher, effect);
        OrderLogicalFrameCheck.Abort();
        Assert.Null(batcher.Capture);
        OrderLogicalFrameCheck.ExitLegacy(null);
        OrderLogicalFrameCheck.ExitLegacy(batcher);
        Assert.Null(batcher.Capture);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndCollectsRealMeshesAndCachesWithLocalMissingCoverage(bool gpu) => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), gpu ? nameof(GpuMeshProbe) : nameof(LegacyMeshProbe), ("CUO_ORDER_CHECK", "1"));
    public static void LegacyMeshProbe()
    {
        var world = new World(); var chunk = MeshChunk(world);
        var layer = chunk.Mesh.Statics;
        layer.VertexBuffer = new ClassicUO.UnitTests.Graphics.RecordingGfxDevice { Record = false }.CreateBuffer(ClassicUO.Graphics.GfxBufferKind.QuadVertices, 384, true);
        layer.VisibleSpriteCount = 2;
        Get<short[]>(layer, "_visibleIndexData")[6] = 4;
        for (int i = 0; i < 2; i++) layer.Vertices[i] = new()
        {
            Position0 = new(100, 100, 200 + i * 2), Position1 = new(130, 100, 200 + i * 2),
            Position2 = new(130, 130, 200 + i * 2), Position3 = new(100, 130, 200 + i * 2), Hue0 = Vector3.One
        };
        using var cache = new LegacyItemCache(); var item = Item.Create(world, 0x40000001);
        cache.Entries[0] = new() { Item = item, First = 0, Count = 1 };
        cache.Instances[0] = new() { DestinationX = 100, DestinationY = 100, DestinationW = 30, DestinationH = 30, Depth = 201, HueAlpha = 1 };
        Begin(world, [chunk]); var scene = Scene;
        OrderLogicalFrameCheck.LegacyResident(cache, 0, 0, 0);
        OrderLogicalFrameCheck.LegacyUnsupported();
        OrderLogicalFrameCheck.End();
        Assert.Equal(3, scene.Counts[1].CompletePairs);
        Assert.Equal(0, scene.Counts[1].UnexpectedCpu);
        Assert.Equal(1, Get<long[]>(State, "Missing")[(int)OrderMissing.Unsupported]);
        Assert.Equal(0, scene.PartCount);
    }
    public static void GpuMeshProbe()
    {
        var world = new World(); var chunk = MeshChunk(world); var gpu = Gpu();
        ConfigureMesh(gpu, chunk);
        var item = Item.Create(world, 0x40000001);
        var cache = new GpuItemCache(); cache.Entries[0] = new() { Item = item, InstStart = 0, InstCount = 1 };
        cache.Instances[0] = Sprite(item.CalculateDepthZ() + .5f);
        Begin(world, [chunk, chunk], gpu); // duplicate bake source must count a miss, never throw
        var scene = Scene;
        OrderLogicalFrameCheck.GpuCachedItems(cache, 0, 1, 0, 0, false, 0);
        gpu.DynamicDrawn = 1;
        OrderLogicalFrameCheck.End(captured: 1);
        Assert.True(scene.Counts[1].CompletePairs >= 2);
        var missing = Get<long[]>(State, "Missing");
        Assert.Equal(1, missing[(int)OrderMissing.MeshSource]);
        Assert.Equal(2, missing[(int)OrderMissing.DuplicateMesh]);
        Assert.Equal(0, missing[(int)OrderMissing.Submission]);
        Assert.Equal(0, missing[(int)OrderMissing.UnvisitedChunk]);
        Assert.Null(gpu.OrderCheckSubmission);
    }

    [Fact]
    public void GpuMeshOrdinalsKeepWobbleOnItsSourceAndAdvanceForRepeatedKeys() => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), nameof(OrdinalProbe), ("CUO_ORDER_CHECK", "1"));
    public static void OrdinalProbe()
    {
        var world = new World(); var chunk = MeshChunk(world); var gpu = Gpu();
        var heads = Get<TileListObject[]>(chunk, "_heads");
        var b = heads[1]; heads[1] = null; heads[0].TNext = b; b.TPrevious = heads[0]; b.Y = 0;
        ConfigureMesh(gpu, chunk, true);
        Begin(world, [chunk], gpu);
        Get<Dictionary<uint, uint>>(State, "ChunkPrefixes")[0] = 0;
        typeof(OrderLogicalFrameCheck).GetMethod("CollectMeshes", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        Assert.Equal(3, Scene.PartCount);
        Assert.Equal(new long[] { 0, 0, 1 }, Scene.Parts.ToArray().Select(p => p.CpuTie.Draw));
        Assert.Equal(new[] { 0, 1, 2 }, Scene.Parts.ToArray().Select(p => p.GpuSource));
        Assert.Equal(1, Get<long[]>(State, "Missing")[(int)OrderMissing.MeshSource]);
        OrderLogicalFrameCheck.Abort();
    }
    private static void ConfigureMesh(WorldRenderer gpu, Chunk chunk, bool repeated = false)
    {
        var instances = new[] { Sprite(200), Sprite(200), Sprite(202), Sprite(205) };
        instances[1].Light = SpriteInstance.LightWobble;
        uint ka = BakeJob.ObjectKey(0, true, 0, 0), kb = repeated ? ka : BakeJob.ObjectKey(8, true, 0, 0);
        var store = (ChunkStore)RuntimeHelpers.GetUninitializedObject(typeof(ChunkStore));
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet)); Set(pack, "BlocksX", 1);
        Set(store, "_pack", pack); Set(store, "_map", new Dictionary<int, int> { [0] = 0 });
        var stateField = typeof(ChunkStore).GetField("_state", Fields);
        var states = Array.CreateInstance(stateField.FieldType.GetElementType(), 1);
        states.SetValue(Enum.ToObject(stateField.FieldType.GetElementType(), 4), 0); stateField.SetValue(store, states);
        Set(store, "_first", new[] { 0 }); Set(store, "_count", new[] { 4 });
        Set(store, "_cpuInst", instances); Set(store, "_cpuKeys", new[] { ka, ka, kb, uint.MaxValue });
        Set(gpu, "Chunks", store); Set(gpu, "_table", new[] { new ChunkDraw { First = 0, Prefix = 0 } });
        Set(gpu, "_chunkCount", 1); Set(gpu, "_instances", 4);
    }

    [Fact]
    public void MissingCpuAndEffectReferencesAreReportedByCauseEvenWithoutAPair() => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), nameof(MissingReferenceProbe), ("CUO_ORDER_CHECK", "1"));
    public static void MissingReferenceProbe()
    {
        var world = new World(); var gpu = Gpu();
        Begin(world, [], gpu);
        OrderLogicalFrameCheck.GpuObject(new Mobile(world, 1), [Sprite(201)], 0, 0, false, 0);
        OrderLogicalFrameCheck.GpuEffect(new FixedEffect(world, null, 100, 0, 1000, 1), [Sprite(201)], 1, false);
        Assert.Equal(1, Scene.PartCount);
        gpu.DynamicDrawn = 1;
        OrderLogicalFrameCheck.End(captured: 1);
        var missing = Get<long[]>(State, "Missing");
        Assert.Equal(1, missing[(int)OrderMissing.CpuRecipe]);
        Assert.Equal(1, missing[(int)OrderMissing.CpuReference]);
        Assert.Equal(1, missing[(int)OrderMissing.Effect]);
        Assert.Equal(1, Get<long[]>(State, "WindowPartial")[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndUsesActualExplicitSubmissionAndKeepsUnrelatedPairsComplete(bool missing) => ReplayCpuProbe.Run(
        typeof(OrderLogicalFixTests), missing ? nameof(MissingTieProbe) : nameof(ExplicitProbe), ("CUO_ORDER_CHECK", "1"));
    public static void ExplicitProbe() => ExplicitEnd(false);
    public static void MissingTieProbe() => ExplicitEnd(true);
    private static void ExplicitEnd(bool missing)
    {
        var world = new World(); var gpu = Gpu(); gpu.ExplicitTieOrder = true;
        var a = Item.Create(world, 0x40000001); var b = Item.Create(world, 0x40000002);
        var c = Item.Create(world, 0x40000003); c.X = 1;
        Begin(world, [], gpu); Set(State, "Explicit", true); Set(State, "Camera", 0x80000000u);
        var scene = Scene;
        OrderLogicalFrameCheck.ReferenceLists([], [a, b, c], [], []);
        OrderLogicalFrameCheck.GpuObject(a, [Sprite(201)], 0, 0, false, 0, 200.5f);
        OrderLogicalFrameCheck.GpuObject(b, [Sprite(201)], 0, 0, false, 1, 200.5f);
        OrderLogicalFrameCheck.GpuObject(c, [Sprite(202)], 0, 0, false, 2, 201.5f);
        var merge = new TieOrderMerge();
        merge.AddRun([new TiePrimitive(102, 20050, 0, 0, default, 1), new TiePrimitive(101, 20050, 0, 0, default, 2), new TiePrimitive(100, 20150, 0, 0, default, 3)]);
        merge.Build(); Set(gpu, "_tieMerge", merge);
        var draws = merge.Draws.ToArray();
        // Reverse the stack tie; corrupting the actual submitted order must be visible.
        draws[0] = draws[0] with { Order = 2 }; draws[1] = draws[1] with { Order = 1 };
        if (missing) draws[2] = draws[2] with { Order = 0 };
        Set(gpu, "_tieFrame", draws); gpu.DynamicDrawn = 3;
        OrderLogicalFrameCheck.GpuUnsupported();
        OrderLogicalFrameCheck.End(captured: 3);
        Assert.Equal(1, scene.Counts[2].IntraParity);
        Assert.Equal(1, scene.Counts[2].IntraComplete);
        Assert.Equal(missing ? 0 : 1, scene.Counts[2].CompletePairs);
        Assert.Equal(missing ? 1 : 0, scene.Counts[2].Incomplete);
        Assert.Equal(missing ? 1 : 0, Get<long[]>(State, "Missing")[(int)OrderMissing.Submission]);
        Assert.Equal(1, Get<long[]>(State, "Missing")[(int)OrderMissing.Unsupported]);
        Assert.Equal(1, Get<long[]>(State, "WindowPartial")[1]);
        Assert.Equal(0, Get<long[]>(State, "WindowIncomplete")[1]);
        var text = (string)typeof(OrderLogicalFrameCheck).GetMethod("MissingText", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, [Get<long[][]>(State, "WindowMissing")[1]]);
        Assert.Contains("Unsupported:1", text);
        Assert.Contains(missing ? "Submission:1" : "Submission:0", text);
    }

    private static WorldRenderer Gpu()
    {
        var gpu = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        Set(gpu, "_table", Array.Empty<ChunkDraw>()); Set(gpu, "_ovTable", new OverrideEntry[16]);
        Set(gpu, "_view", new RectI(0, 0, 1000, 1000)); Set(gpu, "_dynFirst", 100u);
        return gpu;
    }
    private static Chunk MeshChunk(World world)
    {
        var chunk = new Chunk(world);
        var a = new Static(world) { InChunkMesh = true, MeshSpriteIndex = 0, AllowedToDraw = true, AlphaHue = 255 };
        var b = new Static(world) { InChunkMesh = true, MeshSpriteIndex = 1, AllowedToDraw = true, AlphaHue = 255, Y = 1 };
        // Reproduce retained tile heads without requiring pack/tiledata or a native device.
        var heads = Get<TileListObject[]>(chunk, "_heads"); heads[0] = a; heads[1] = b;
        return chunk;
    }
}
#endif
