using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Xunit;
using Xunit.Abstractions;
using Oracle = ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f.FrozenEffectMobileOrder54145fe6f;
using OldPiece = ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f.EffectOrderPiece;
#if CUO_DEVTOOLS
using ClassicUO.OrderDiagnostics;
#endif

namespace ClassicUO.UnitTests.Game.Scenes;

// Opt in at discovery, so ordinary focused/full runs never execute a timing benchmark.
public sealed class EffectOrderPerformanceFactAttribute : FactAttribute
{
    public EffectOrderPerformanceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CUO_EFFECT_ORDER_PERF") != "1")
            Skip = "Set CUO_EFFECT_ORDER_PERF=1 (and CUO_ORDER_CHECK=1 for checker timings).";
    }
}

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileOrderPerformanceTests(ITestOutputHelper output)
{
    [EffectOrderPerformanceFact, Trait("Category", "Performance")]
    public void DenseTownThousandEffects() => Run([100, 200, 300],
        includeFrozen: Environment.GetEnvironmentVariable("CUO_EFFECT_ORDER_PERF_FROZEN") != "0");

    // The supplied client log has 1,789 captured mobiles. Exercise that scale too; the frozen
    // quadratic oracle is already measured above and would dominate this supplementary run.
    [EffectOrderPerformanceFact, Trait("Category", "Performance")]
    public void ArtSceneScaleThousandEffects() => Run([1800], includeFrozen: false);

    [EffectOrderPerformanceFact, Trait("Category", "Performance")]
    public void SceneryBoundaryPreparation()
    {
        foreach (int mobiles in new[] { 300, 1800 })
        {
            using var fixture = new Town(mobiles, true, false);
            var frame = fixture.Frame;
            var boundary = typeof(EffectMobileFrame).GetMethod("Boundary", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Func<float, bool>>(frame);
            int matches = 0;
            void Scan()
            {
                for (int tile = 0; tile < 2400; tile++)
                {
                    float depth = 2950.78f + tile % 60 - 30 + tile / 60 - 20;
                    // Exact pre-optimization Boundary, retained here solely for timing comparison.
                    foreach (ref readonly var strip in frame.Strips)
                        if (MathF.Abs(MathF.Round(depth * 100) - MathF.Round(strip.Depth * 100)) <= 1)
                        { matches++; break; }
                }
            }
            void Indexed()
            {
                frame.Generation++; // Includes sorting once per frame, not just binary searches.
                for (int tile = 0; tile < 2400; tile++)
                    if (boundary(2950.78f + tile % 60 - 30 + tile / 60 - 20)) matches++;
            }
            string context = $"mobiles={mobiles} strips={frame.Strips.Length} queries=2400";
            Measure("boundary-original-scan", Scan, context, operations: 2400);
            Measure("boundary-indexed", Indexed, context, operations: 2400);
            GC.KeepAlive(matches);
        }
    }

    [EffectOrderPerformanceFact, Trait("Category", "Performance")]
    public void AdversarialConflictFallback()
    {
#if CUO_DEVTOOLS
        Assert.True(OrderInvariantCheck.On);
#endif
        int effects = int.TryParse(Environment.GetEnvironmentVariable("CUO_CONFLICT_EFFECTS"), out int n) ? n : 1000;
        bool? previous = EffectMobileOrder.OverrideForTests;
        var console = Console.Out;
        EffectMobileOrder.OverrideForTests = true;
        Console.SetOut(new CountingWriter());
        Log.Start(LogTypes.Info);
        Log.Resume(LogTypes.Info);
        try
        {
            foreach (int owners in new[] { 128, 129, 1800 })
            foreach (bool gpu in new[] { false, true })
            {
                var world = new World();
                var bounds = new Rectangle(0, 0, 80, 140);
                var strips = new EffectOrderPiece[owners * 2];
                var mobiles = new Mobile[owners];
                for (int i = 0; i < owners; i++)
                {
                    bool last = i == owners - 1;
                    mobiles[i] = Mobile.Create(world, (uint)i + 1);
                    strips[i * 2] = new(bounds, last ? 199 : 200, 100, 7, i + 1, last ? 198 : 203, new Point(i, 0));
                    strips[i * 2 + 1] = strips[i * 2] with { Depth = last ? 201 : 202 };
                }
                var frame = new EffectMobileFrame();
                frame.Begin(gpu, 0);
                void Set(string name, object value) => typeof(EffectMobileFrame)
                    .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(frame, value);
                Set("_strips", strips); Set("_stripCount", strips.Length);
                Set("_mobiles", mobiles); Set("_mobileCount", mobiles.Length);
                var result = frame.Apply(bounds, 201.5f, 100, 1);
                Assert.Equal(EffectOrderDecision.ConflictResolvedIntact, result.Decision);
                void Production()
                {
                    frame.Generation++;
                    for (int e = 0; e < effects; e++)
                        result = frame.Apply(bounds, 201.5f, 100, 1);
                }
                string context = $"adversarial owners={owners} strips={strips.Length} gpu={gpu} effects={effects}";
                Measure("conflict-production", Production, context, effects);
#if CUO_DEVTOOLS
                void Checker()
                {
                    frame.Generation++;
                    ResetChecker();
                    var input = new EffectSpriteInput { X = 100, Y = 100, Graphic = 0x37CC, Source = mobiles[0] };
                    for (int e = 0; e < effects; e++)
                        OrderInvariantCheck.Observe(frame, bounds, 201.5f, result, in input);
                }
                Measure("conflict-checker", Checker, context, effects);
#endif
                EffectMobileFrame.End();
                world.Clear();
            }
        }
        finally
        {
            EffectMobileFrame.End();
            Log.Flush();
            Log.Pause();
            Console.SetOut(console);
            EffectMobileOrder.OverrideForTests = previous;
        }
    }

    private void Run(int[] mobileCounts, bool includeFrozen)
    {
#if CUO_DEVTOOLS
        Assert.True(OrderInvariantCheck.On, "Start the test process with CUO_ORDER_CHECK=1.");
#endif
        bool? previous = EffectMobileOrder.OverrideForTests;
        TextWriter console = Console.Out;
        var sink = new CountingWriter();
        EffectMobileOrder.OverrideForTests = true;
        // Exercise the real logger, timestamp and formatting (written by its thread), without terminal/disk latency.
        Console.SetOut(sink);
        Log.Start(LogTypes.Info);
        Log.Resume(LogTypes.Info);
        try
        {
            foreach (int mobiles in mobileCounts)
            foreach (bool gpu in new[] { false, true })
            foreach (bool scattered in new[] { false, true })
            {
                using var fixture = new Town(mobiles, gpu, scattered);
                var frame = fixture.Frame;
                var oldStrips = frame.Strips.ToArray().Select(Old).ToArray();
                var oldScenery = frame.Scenery.ToArray().Select(Old).ToArray();
                var results = new EffectOrderResult[1000];
                int checksum = 0;
                void Production()
                {
                    frame.Generation++; // Include rebuilding the broad phase once per simulated frame.
                    for (int i = 0; i < results.Length; i++)
                    {
                        var e = fixture.Effects[i];
                        results[i] = frame.Apply(e.Bounds, e.Depth, e.X, e.Owner, e.Anchor);
                        checksum ^= (int)results[i].Key;
                    }
                }
                void Frozen()
                {
                    foreach (var e in fixture.Effects)
                        checksum ^= (int)Oracle.Resolve(e.Bounds, e.Depth, e.X, oldStrips, oldScenery, true, gpu, frame.CameraKey).Key;
                }
                string context = $"mobiles={mobiles} strips={frame.Strips.Length} scenery={frame.Scenery.Length} gpu={gpu} scattered={scattered}";
                Measure("production", Production, context);
#if CUO_DEVTOOLS
                void Checker()
                {
                    // Include a sampled frame, summaries and the initial flag burst on every pass.
                    frame.Generation++; // Include per-frame checker joins; also conservatively rebuilds the shared query.
                    ResetChecker();
                    for (int i = 0; i < results.Length; i++)
                    {
                        var e = fixture.Effects[i];
                        var input = new EffectSpriteInput { X = (ushort)e.X, Y = 100, Graphic = 0x37CC, AnimGraphic = 0x37CC };
                        OrderInvariantCheck.Observe(frame, e.Bounds, e.Depth, results[i], in input, e.Anchor);
                    }
                }
                Measure("checker-added", Checker, context);
#endif
                if (includeFrozen) Measure("frozen-54145fe6f", Frozen, context);
                Log.Flush();
                output.WriteLine($"{context} checksum={checksum} log-characters={sink.Characters}");
                sink.Characters = 0;
            }
        }
        finally
        {
            Log.Flush();
            Log.Pause();
            Console.SetOut(console);
            EffectMobileOrder.OverrideForTests = previous;
        }
    }

    private void Measure(string name, Action action, string context, int operations = 1000)
    {
        // Let tiered JIT settle as well as warming retained scratch capacity. The frozen oracle
        // takes seconds per frame and needs only one warm pass; it is not a production target.
        int warmPasses = name.StartsWith("conflict-") ? 1 : name == "frozen-54145fe6f" ? 1 : name == "production" ? 64 : 8;
        for (int i = 0; i < warmPasses; i++) action();
        var times = new double[5];
        long allocated = 0;
        for (int i = 0; i < times.Length; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            action();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(times);
        output.WriteLine($"{context} case={name} ms/{operations} median={times[2]:F3} min={times[0]:F3} max={times[4]:F3} bytes/frame={allocated / 5}");
    }

    private static OldPiece Old(EffectOrderPiece p) => new(p.Bounds, p.Depth, p.TileX, p.Rank, p.Owner, p.Anchor);

#if CUO_DEVTOOLS
    private static void ResetChecker()
    {
        foreach (string field in new[] { "_generation", "_nextSample", "_nextSummary", "_flags" })
        {
            var f = typeof(OrderInvariantCheck).GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!;
            f.SetValue(null, f.FieldType == typeof(long) ? (object)0L : field == "_generation" ? -1 : 0);
        }
    }
#endif

    private sealed class CountingWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        internal long Characters;
        public override void Write(char value) => Characters++;
        public override void Write(string value) => Characters += value?.Length ?? 0;
        public override void WriteLine(string value) => Characters += (value?.Length ?? 0) + 1;
    }

    private readonly record struct Effect(Rectangle Bounds, float Depth, int X, int Owner, Point Anchor);

    private sealed class Town : IDisposable
    {
        private readonly World _world = new();
        internal readonly EffectMobileFrame Frame = new();
        internal readonly Effect[] Effects = new Effect[1000];

        internal Town(int count, bool gpu, bool scattered)
        {
            var rng = new Random(0x37CC);
            var strips = new List<EffectOrderPiece>();
            var mobiles = new Mobile[count];
            for (int i = 0; i < count; i++)
            {
                int tx = i % 20 - 10, ty = i / 20 - count / 40;
                int px = (tx - ty) * 22, py = (tx + ty) * 22;
                float depth = 2950.28f + tx + ty;
                mobiles[i] = Mobile.Create(_world, (uint)i + 1);
                int parts = rng.Next(2, 9);
                for (int part = 0; part < parts; part++)
                    strips.Add(new(new Rectangle(px - 40 + rng.Next(-8, 9), py - 100 + part * 8, 80, 70),
                        depth + part * 2, 1200 + tx, 7, i + 1, depth + 1, new Point(px, py)));
            }
            var scenery = new List<EffectOrderPiece>();
            for (int tile = 0; tile < 2400; tile++)
            {
                int tx = tile % 60 - 30, ty = tile / 60 - 20;
                var bounds = new Rectangle((tx - ty) * 22 - 22, (tx + ty) * 22 - rng.Next(44, 160), 60, 140);
                for (int rank = 0; rank < (gpu ? 8 : 1); rank++)
                    scenery.Add(new(bounds, 2950.28f + tx + ty + .5f, 1200 + tx, rank, 0, 0));
            }
            Frame.Begin(gpu, Oracle.Key(2950, 1200, 7));
            Set("_strips", strips.ToArray()); Set("_stripCount", strips.Count);
            Set("_scenery", scenery.ToArray()); Set("_sceneryCount", scenery.Count);
            Set("_mobiles", mobiles); Set("_mobileCount", mobiles.Length);
            for (int i = 0; i < Effects.Length; i++)
            {
                int tx = scattered ? i % 25 - 12 : 0, ty = scattered ? i / 25 % 25 - 12 : 0;
                int px = (tx - ty) * 22, py = (tx + ty) * 22;
                Effects[i] = new(new Rectangle(px - 29, py - 96, 80, 140), 2949.79f + tx + ty,
                    1200 + tx, 0, new Point(px, py));
            }
        }

        private void Set(string name, object value) => typeof(EffectMobileFrame)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Frame, value);

        public void Dispose()
        {
            EffectMobileFrame.End();
            _world.Clear();
        }
    }
}
