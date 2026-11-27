using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Game.Scenes;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;
using Xunit;
#if CUO_DEVTOOLS
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Xml.Linq;
using ClassicUO.OrderDiagnostics;
#endif

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileOrderQueryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OptimizedFrameEqualsUnoptimizedOnDifferentialFuzzLayouts(bool gpu)
    {
        // Reuse the existing generator without changing the differential/conflict tests or oracle.
        var generate = typeof(EffectMobileOrderDifferentialTests).GetMethod("Generate", BindingFlags.NonPublic | BindingFlags.Static)!;
        var random = new Random(0x54145);
        var frame = new EffectMobileFrame();
        bool? previous = EffectMobileOrder.OverrideForTests;
        try
        {
            for (int index = 0; index < 2048; index++)
            {
                object layout = generate.Invoke(null, [random, index])!;
                T Get<T>(string name) => (T)layout.GetType().GetProperty(name)!.GetValue(layout)!;
                var units = Get<EffectOrderPiece[][]>("Units");
                var bounds = Get<Rectangle>("Bounds");
                float depth = Get<float>("Depth");
                int x = Get<int>("TileX"), attached = Get<int>("Attached");
                uint camera = Get<uint>("Camera");
                var anchor = Get<Point>("Anchor");
                for (int permutation = 0; permutation < 4; permutation++)
                {
                    var shuffled = units.Select(u => (EffectOrderPiece[])u.Clone()).ToArray();
                    var scenery = (EffectOrderPiece[])Get<EffectOrderPiece[]>("Scenery").Clone();
                    if (permutation != 0)
                    {
                        random.Shuffle(shuffled);
                        foreach (var unit in shuffled) random.Shuffle(unit);
                        random.Shuffle(scenery);
                    }
                    var strips = shuffled.SelectMany(u => u).ToArray();
                    // Also interleave pieces from different owners: an owner's later run may
                    // be disjoint even though an earlier run overlaps the effect.
                    if (permutation == 3) random.Shuffle(strips);
                    Install(frame, gpu, camera, strips, scenery);
                    foreach (bool enabled in new[] { false, true })
                    {
                        EffectMobileOrder.OverrideForTests = enabled;
                        var expected = EffectMobileOrder.Resolve(bounds, depth, x, strips, scenery, enabled, gpu, camera, attached, anchor);
                        var actual = frame.Apply(bounds, depth, x, attached, anchor);
                        Assert.Equal(expected, actual); // Includes chosen/blocking witnesses, not just render output.
                        Assert.Equal(BitConverter.SingleToInt32Bits(expected.Depth), BitConverter.SingleToInt32Bits(actual.Depth));
#if CUO_DEVTOOLS
                        frame.Query(bounds, out var selected, out var obstacles);
                        var opposite = frame.Resolve(bounds, depth, x, enabled, !gpu, attached, anchor);
                        var rawOpposite = EffectMobileOrder.Resolve(bounds, depth, x, strips, scenery, enabled, !gpu, camera, attached, anchor);
                        Assert.Equal(rawOpposite, opposite);
                        var original = new EffectOrderResult(depth, EffectMobileOrder.Key(depth, x, 7), EffectOrderDecision.Unchanged);
                        foreach (var unit in shuffled)
                        {
                            int owner = unit[0].Owner;
                            Assert.Equal(OrderInvariantRules.Evaluate(strips, owner, bounds, actual, gpu, camera),
                                OrderInvariantRules.Evaluate(selected, owner, bounds, actual, gpu, camera));
                            // Observe calls Crossings only for overlapping owners. A chosen owner's envelope
                            // remains in the query even when the observation belongs to another owner.
                            if (!unit.Any(p => bounds.Intersects(p.Bounds))) continue;
                            Assert.Equal(OrderInvariantRules.Crossings(strips, scenery, owner, bounds, original, actual, gpu, camera),
                                OrderInvariantRules.Crossings(selected, obstacles, owner, bounds, original, actual, gpu, camera));
                            if (actual.ChosenMobile != 0)
                                Assert.Equal(OrderInvariantRules.Crossings(selected, obstacles, owner, bounds, original, actual, gpu, camera),
                                    OrderInvariantRules.Crossings(selected, obstacles, actual.ChosenMobile, bounds, original, actual, gpu, camera));
                            Assert.Equal(OrderInvariantRules.ParityMismatch(strips, owner, bounds, actual, opposite, gpu, camera),
                                OrderInvariantRules.ParityMismatch(selected, owner, bounds, actual, opposite, gpu, camera));
                        }
#endif
                    }
                }
            }
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileOrder.OverrideForTests = previous;
        }
    }

    [Fact]
    public void QueryRetainsWholeUnitsAndInputOrderAcrossSceneryTreeLeaves()
    {
        var bounds = new Rectangle(0, 0, 20, 20);
        var outside = new Rectangle(100, 100, 20, 20);
        EffectOrderPiece[] strips =
        [
            new(bounds, 200, 100, 7, 1, 201), new(outside, 204, 100, 7, 1, 201),
            new(outside, 202, 100, 7, 2, 203), new(bounds, 206, 100, 7, 3, 205)
        ];
        var scenery = Enumerable.Range(0, 1025).Select(i =>
            new EffectOrderPiece(i % 19 == 0 ? bounds : outside, i, 100, i % 8, 0, 0)).ToArray();
        var query = new EffectOrderQuery();
        query.Build(strips, scenery);
        query.Select(bounds, strips, scenery);
        Assert.Equal(new[] { strips[0], strips[1], strips[3] }, query.Strips.ToArray());
        Assert.Equal(scenery.Where(s => bounds.Intersects(s.Bounds)), query.Scenery.ToArray());
        query.Select(new Rectangle(500, 500, 20, 20), strips, scenery);
        Assert.True(query.Strips.IsEmpty);
        Assert.True(query.Scenery.IsEmpty);
        query.Build([], []);
        query.Select(bounds, [], []);
        Assert.True(query.Strips.IsEmpty);
    }

    [Theory]
    [InlineData(false, 204.01f, 2643367u)]
    [InlineData(true, 204f, 2643240u)]
    public void RepeatedOwnerFrameEqualsRawIncludingLaterDisjointExtremum(bool gpu, float depth, uint key)
    {
        var bounds = new Rectangle(0, 0, 80, 140);
        var outside = new Rectangle(1000, 1000, 10, 10);
        EffectOrderPiece[] strips =
        [
            new(bounds, 200, 100, 7, 10, 199),
            new(outside, 100, 100, 7, 20, 199),
            new(outside, 204, 100, 7, 10, 199)
        ];
        var frame = new EffectMobileFrame();
        try
        {
            Install(frame, gpu, 0, strips, []);
            var expected = new EffectOrderResult(depth, key, EffectOrderDecision.Adjusted);
            Assert.Equal(expected, EffectMobileOrder.Resolve(bounds, 201, 100, strips, [], true, gpu, 0));
            Assert.Equal(expected, frame.Resolve(bounds, 201, 100, true, gpu));
            // Repeated-run fallback and query rebuilds must retain warmed storage.
            for (int pass = 0; pass < 3; pass++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 128; i++)
                {
                    frame.Generation++;
                    frame.Resolve(bounds, 201, 100, true, gpu);
                }
                if (pass != 0) Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Install(frame, gpu, 0, strips[..2], []);
            frame.Query(bounds, out var selected, out _);
            Assert.Equal(new[] { strips[0] }, selected.ToArray());
        }
        finally { EffectMobileFrame.End(); }
    }

    [Fact]
    public void DiagnosticOwnerRangesRetainMissesAndRebuildWithoutDroppingRepeatedRuns()
    {
        var bounds = new Rectangle(0, 0, 20, 20);
        var outside = new Rectangle(100, 100, 20, 20);
        EffectOrderPiece[] strips =
        [
            new(bounds, 200, 100, 7, 1, 201), new(outside, 204, 100, 7, 1, 201),
            new(bounds, 202, 100, 7, 2, 203)
        ];
        var query = new EffectOrderQuery();
        query.Build(strips, []);
        Assert.Equal(strips.Take(2), query.OwnerPieces(1, strips).ToArray());
        Assert.True(query.OwnerPieces(99, strips).IsEmpty);
        strips = [..strips, strips[0] with { Depth = 210 }];
        query.Build(strips, []);
        // Rules still filter by serial, so returning the full source for a noncontiguous owner
        // retains the original exhaustive checker behavior on synthetic input.
        Assert.Equal(strips, query.OwnerPieces(1, strips).ToArray());
        query.Build([], []);
        Assert.True(query.OwnerPieces(1, []).IsEmpty);
    }

    [Fact]
    public void SceneryBroadPhaseIsConservativeEvenForDegenerateAndOverflowingRectangles()
    {
        var random = new Random(0xB0A);
        int Coordinate() => random.Next(3) == 0 ? int.MaxValue - random.Next(40) : random.Next(-100, 101);
        var scenery = Enumerable.Range(0, 500).Select(i => new EffectOrderPiece(
            new Rectangle(Coordinate(), Coordinate(), random.Next(-10, 100), random.Next(-10, 100)), i, 0, 0, 0, 0)).ToArray();
        for (int i = 0; i < 100; i++)
        {
            var bounds = new Rectangle(Coordinate(), Coordinate(), random.Next(-10, 100), random.Next(-10, 100));
            EffectOrderPiece[] strips = [new(new Rectangle(-200, -200, int.MaxValue, int.MaxValue), 1, 0, 0, 1, 0)];
            var query = new EffectOrderQuery();
            query.Build(strips, scenery);
            query.Select(bounds, strips, scenery);
            var expected = bounds.Intersects(strips[0].Bounds) ? scenery.Where(s => bounds.Intersects(s.Bounds)).ToArray() : [];
            Assert.Equal(expected, query.Scenery.ToArray());
        }
    }

    [Fact]
    public void SortedBoundaryLookupEqualsOriginalScanAndInvalidatesAfterCollection()
    {
        var frame = new EffectMobileFrame();
        var boundary = typeof(EffectMobileFrame).GetMethod("Boundary", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Func<float, bool>>(frame);
        var random = new Random(0xDE07);
        try
        {
            for (int generation = 0; generation < 10; generation++)
            {
                var strips = Enumerable.Range(0, 300).Select(i => new EffectOrderPiece(default,
                    i < 5 ? new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 167772.16f, -167772.16f }[i]
                        : random.Next(-5000, 5000) / 100f, 0, 0, i + 1, 0)).ToArray();
                Install(frame, false, 0, strips, []);
                foreach (float depth in strips.Select(p => p.Depth).Concat(Enumerable.Range(0, 1000).Select(_ => random.Next(-5000, 5000) / 100f)))
                    Assert.Equal(strips.Any(p => MathF.Abs(MathF.Round(depth * 100) - MathF.Round(p.Depth * 100)) <= 1), boundary(depth));
                Set(frame, "_stripCount", 1); // Same frame, geometry appended/changed since the last query.
                Assert.False(boundary(100));
            }
        }
        finally { EffectMobileFrame.End(); }
    }

    [Fact]
    public void RebuildingQueryAndBoundaryEachFrameAllocatesNothingAfterWarmup()
    {
        var frame = new EffectMobileFrame();
        var strips = Enumerable.Range(0, 1500).Select(i => new EffectOrderPiece(
            new Rectangle(i / 5 % 20 * 22, i / 100 * 22, 80, 140), 200 + i % 5 * 2, 100, 7, i / 5 + 1, 201)).ToArray();
        var scenery = Enumerable.Range(0, 19200).Select(i => new EffectOrderPiece(
            new Rectangle(i / 8 % 60 * 22, i / 480 * 22, 60, 100), 200, 100, i % 8, 0, 0)).ToArray();
        var boundary = typeof(EffectMobileFrame).GetMethod("Boundary", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Func<float, bool>>(frame);
        bool? previous = EffectMobileOrder.OverrideForTests;
        try
        {
            Install(frame, true, EffectMobileOrder.Key(200, 100, 7), strips, scenery);
            EffectMobileOrder.OverrideForTests = true;
            uint checksum = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                // Cross tiered-JIT call thresholds on the frame-build helpers before measuring.
                for (int generation = 0; generation < (pass == 0 ? 64 : 5); generation++)
                {
                    frame.Generation++;
                    for (int effect = 0; effect < 1000; effect++)
                    {
                        checksum ^= frame.Apply(new Rectangle(effect % 25 * 22, effect / 25 % 25 * 22, 80, 140), 199.79f, 100).Key;
                        if (boundary(199.99f)) checksum++;
                    }
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (pass != 0) Assert.Equal(0, allocated);
            }
            GC.KeepAlive(checksum);
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileOrder.OverrideForTests = previous;
        }
    }

#if CUO_DEVTOOLS
    [Theory]
    [InlineData(3, false)]
    [InlineData(70, false)]
    [InlineData(3, true)]
    [InlineData(70, true)]
    public void CheckerMobileJoinDeduplicatesRepeatedRunsButKeepsDistinctPreparedIndices(int runs, bool duplicateSerial)
    {
        var world = new World();
        var frame = new EffectMobileFrame();
        var join = new OrderInvariantMobiles();
        try
        {
            var a = Mobile.Create(world, 10);
            var b = Mobile.Create(world, 20);
            var mobiles = duplicateSerial ? new[] { a, b, a } : new[] { a, b };
            frame.Begin(false, 0);
            Set(frame, "_mobiles", mobiles); Set(frame, "_mobileCount", mobiles.Length);
            var strips = Enumerable.Range(0, runs).Select(i =>
                new EffectOrderPiece(default, 200 + i % 3, 100, 7, i % 2 == 0 ? 10 : 20, 199)).ToArray();
            var expected = duplicateSerial ? new[] { 0, 1, 2 } : new[] { 0, 1 };
            Assert.Equal(expected, join.Select(frame, strips).ToArray());
            Assert.Equal(expected, join.Select(frame, strips).ToArray());
            Assert.True(join.Select(frame, []).IsEmpty);
            int checksum = 0;
            for (int pass = 0; pass < 3; pass++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 128; i++)
                {
                    frame.Generation++;
                    checksum += join.Select(frame, strips).Length;
                }
                if (pass != 0) Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            GC.KeepAlive(checksum);
        }
        finally
        {
            EffectMobileFrame.End();
            world.Clear();
        }
    }

    [Fact]
    public async Task CheckerObserveCountsEachMobileOnceAcrossRepeatedRuns()
    {
        // On is read once. Isolate the real enabled checker from tests of disabled preparation;
        // the child runs this same fact with a marker, so a failed enable cannot recurse.
        const string child = "CUO_ORDER_OBSERVE_CHILD";
        if (Environment.GetEnvironmentVariable(child) == "1")
        {
            Assert.True(OrderInvariantCheck.On);
            foreach (int runs in new[] { 3, 70 })
            foreach (bool gpu in new[] { false, true }) ObserveRepeatedRuns(runs, gpu);
            return;
        }
        string results = Path.Combine(Path.GetTempPath(), $"cuo-order-observe-{Guid.NewGuid():N}.trx");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("vstest");
        start.ArgumentList.Add(typeof(EffectMobileOrderQueryTests).Assembly.Location);
        start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(EffectMobileOrderQueryTests).FullName}.{nameof(CheckerObserveCountsEachMobileOnceAcrossRepeatedRuns)}");
        start.ArgumentList.Add($"--logger:trx;LogFileName={results}");
        start.Environment[child] = "1";
        start.Environment["CUO_ORDER_CHECK"] = "1";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
            Assert.True(process.ExitCode == 0, await stdout + await stderr);
            var counts = XDocument.Load(results).Descendants().Single(e => e.Name.LocalName == "Counters");
            Assert.Equal("1", counts.Attribute("executed")?.Value);
            Assert.Equal("0", counts.Attribute("failed")?.Value);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            File.Delete(results);
        }
    }

    private static void ObserveRepeatedRuns(int runs, bool gpu)
    {
        var world = new World();
        var frame = new EffectMobileFrame();
        bool? previous = EffectMobileOrder.OverrideForTests;
        var fields = new[] { "_generation", "_nextSample", "_nextSummary", "_flags" }
            .Select(name => typeof(OrderInvariantCheck).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!).ToArray();
        var saved = fields.Select(f => f.GetValue(null)).ToArray();
        long Total(string name) => ((Array)typeof(OrderInvariantCheck)
            .GetField("_counts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Cast<object>()
            .Sum(v => (long)v.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(v)!);
        try
        {
            Assert.True(OrderInvariantCheck.On);
            EffectMobileOrder.OverrideForTests = true;
            var a = Mobile.Create(world, 10);
            var b = Mobile.Create(world, 20);
            var bounds = new Rectangle(0, 0, 80, 140);
            // Keep owner20 at equality, so only owner10 is split even with 70 runs.
            var strips = Enumerable.Range(0, runs).Select(i => new EffectOrderPiece(bounds,
                i % 2 == 1 ? 201 : i % 4 == 0 ? 200 : 202, 100, 7, i % 2 == 0 ? 10 : 20, 199)).ToArray();
            Install(frame, gpu, 0, strips, []);
            Set(frame, "_mobiles", new[] { a, b }); Set(frame, "_mobileCount", 2);
            fields[0].SetValue(null, -1);
            fields[1].SetValue(null, long.MaxValue);
            fields[2].SetValue(null, long.MaxValue);
            fields[3].SetValue(null, 64); // Exhaust detail output; failure counts remain exhaustive.
            var result = new EffectOrderResult(201, EffectMobileOrder.Key(201, 100, 7), EffectOrderDecision.ConflictResolvedIntact, 10);
            var input = new EffectSpriteInput { X = 100, Source = a };
            Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(strips, 10, bounds, result, gpu, 0));
            Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(strips, 20, bounds, result, gpu, 0));
            long checkedBefore = Total("Checked"), splitBefore = Total("Split");
            OrderInvariantCheck.Observe(frame, bounds, 201, result, in input);
            Assert.Equal(2, Total("Checked") - checkedBefore);
            Assert.Equal(1, Total("Split") - splitBefore);
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
            EffectMobileOrder.OverrideForTests = previous;
            EffectMobileFrame.End();
            world.Clear();
        }
    }

    [Fact]
    public void CheckerMobileJoinPreservesPreparedOrderAndDuplicateSerials()
    {
        var world = new World();
        var frame = new EffectMobileFrame();
        var query = new OrderInvariantMobiles();
        try
        {
            var a = Mobile.Create(world, 10);
            var b = Mobile.Create(world, 20);
            var c = Mobile.Create(world, 30);
            var mobiles = new[] { c, a, b, a };
            frame.Begin(true, 0);
            Set(frame, "_mobiles", mobiles); Set(frame, "_mobileCount", mobiles.Length);
            EffectOrderPiece[] strips = [new(default, 1, 0, 7, 10, 0), new(default, 2, 0, 7, 30, 0)];
            Assert.Equal(new[] { 0, 1, 3 }, query.Select(frame, strips).ToArray());
            Assert.True(query.Select(frame, []).IsEmpty);
            frame.Begin(true, 0);
            Set(frame, "_mobiles", new[] { b, c, a }); Set(frame, "_mobileCount", 3);
            Assert.Equal(new[] { 1, 2 }, query.Select(frame, strips).ToArray());
        }
        finally
        {
            EffectMobileFrame.End();
            world.Clear();
        }
    }
#endif

    internal static void Install(EffectMobileFrame frame, bool gpu, uint camera, EffectOrderPiece[] strips, EffectOrderPiece[] scenery)
    {
        frame.Begin(gpu, camera);
        Set(frame, "_strips", strips); Set(frame, "_stripCount", strips.Length);
        Set(frame, "_scenery", scenery); Set(frame, "_sceneryCount", scenery.Length);
    }

    private static void Set(EffectMobileFrame frame, string name, object value) => typeof(EffectMobileFrame)
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(frame, value);
}
