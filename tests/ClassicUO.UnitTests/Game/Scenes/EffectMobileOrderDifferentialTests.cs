using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;
using Xunit.Abstractions;
using Oracle = ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f.FrozenEffectMobileOrder54145fe6f;
using OldPiece = ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f.EffectOrderPiece;
using OldResult = ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f.EffectOrderResult;
using OldDecision = ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f.EffectOrderDecision;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileOrderDifferentialTests(ITestOutputHelper output)
{
    private const int LayoutCount = 2048;
    private const int Seed = 0x54145;
    private sealed record Layout(Rectangle Bounds, float Depth, int TileX, EffectOrderPiece[][] Units,
        EffectOrderPiece[] Scenery, uint Camera, int Attached, Point Anchor);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedLayoutsMatchFrozen54145fe6fExceptExplicitOldConflicts(bool gpu)
    {
        var random = new Random(Seed);
        var timer = Stopwatch.StartNew();
        var decisions = new int[4];
        int exact = 0, conflicts = 0, resolved = 0, intact = 0, blocked = 0, attached = 0, nearest = 0;
        int zeroKeys = 0, maxKeys = 0, windowZero = 0, windowOne = 0;
        for (int index = 0; index < LayoutCount; index++)
        {
            var layout = Generate(random, index);
            var originalUnits = layout.Units.SelectMany(u => u).ToArray();
            AssertContiguousOwners(originalUnits);
            zeroKeys += originalUnits.Count(p => Oracle.Key(p.Depth, p.TileX, p.Rank) == 0);
            maxKeys += originalUnits.Count(p => Oracle.Key(p.Depth, p.TileX, p.Rank) == uint.MaxValue);
            foreach (bool enabled in new[] { false, true })
            {
                EffectOrderResult? baseline = null;
                // Reorder owners AND pieces without inventing interleaved-owner input that collectors
                // cannot produce. Scenery order is independent of owner grouping.
                for (int permutation = 0; permutation < 4; permutation++)
                {
                    var units = layout.Units.Select(u => (EffectOrderPiece[])u.Clone()).ToArray();
                    var scenery = (EffectOrderPiece[])layout.Scenery.Clone();
                    if (permutation != 0)
                    {
                        random.Shuffle(units);
                        foreach (var unit in units) random.Shuffle(unit);
                        random.Shuffle(scenery);
                    }
                    var strips = units.SelectMany(u => u).ToArray();
                    AssertContiguousOwners(strips);
                    var expected = Oracle.Resolve(layout.Bounds, layout.Depth, layout.TileX,
                        strips.Select(Old).ToArray(), scenery.Select(Old).ToArray(), enabled, gpu, layout.Camera);
                    // Tight overlap (effect-mobile-land): one meeting owner is constrained only by the
                    // strips meeting the effect, and an effect already on its requested side of all of
                    // them keeps its submitted depth. The frozen resolver over those strips is the oracle.
                    var meeting = strips.Where(p => layout.Bounds.Intersects(p.Bounds)).ToArray();
                    if (enabled && meeting.Length != 0 && meeting.All(p => p.Owner == meeting[0].Owner))
                    {
                        var original = Oracle.Resolve(layout.Bounds, layout.Depth, layout.TileX, [], [], false, gpu, layout.Camera);
                        bool intactNow = meeting.All(p => Oracle.Passes(original, Old(p), gpu, layout.Camera)
                            == MathF.Round(layout.Depth * 100f) > MathF.Round(p.Anchor * 100f));
                        expected = intactNow ? original : Oracle.Resolve(layout.Bounds, layout.Depth, layout.TileX,
                            meeting.Select(Old).ToArray(), scenery.Select(Old).ToArray(), true, gpu, layout.Camera);
                    }
                    if (gpu && enabled && permutation == 0)
                    {
                        float window = Oracle.Window(expected.Key, layout.Camera);
                        if (window == 0) windowZero++;
                        if (window == 1) windowOne++;
                    }
                    var actual = EffectMobileOrder.Resolve(layout.Bounds, layout.Depth, layout.TileX,
                        strips, scenery, enabled, gpu, layout.Camera, layout.Attached, layout.Anchor);
                    string context = $"seed={Seed}, layout={index}, family={index % 16}, gpu={gpu}, enabled={enabled}, permutation={permutation}";
                    if (expected.Decision != OldDecision.MultiMobileConflict)
                    {
                        AssertExact(expected, actual, context);
                        exact++;
                        if (enabled) decisions[(int)expected.Decision]++;
                    }
                    else
                    {
                        conflicts++;
                        int preferred = ExpectedOwner(layout);
                        int feasible = ExpectedFeasibleOwner(layout);
                        int chosen = actual.ChosenMobile;
                        if (preferred == layout.Attached) attached++; else nearest++;
                        if (actual.Decision is EffectOrderDecision.ConflictResolvedByNearest or EffectOrderDecision.ConflictResolvedIntact)
                        {
                            resolved++;
                            foreach (var unit in layout.Units.Where(u => u.Any(p => layout.Bounds.Intersects(p.Bounds))))
                            {
                                bool front = Passes(actual, unit[0], gpu, layout.Camera);
                                Assert.True(unit.All(p => Passes(actual, p, gpu, layout.Camera) == front),
                                    $"{context}: resolved effect splits owner {unit[0].Owner}");
                            }
                            if (actual.Decision == EffectOrderDecision.ConflictResolvedByNearest)
                            {
                                Assert.True(chosen == feasible, $"{context}: chosen {chosen}, first feasible {feasible}, preferred {preferred}");
                                var selected = layout.Units.Single(u => u[0].Owner == chosen);
                                bool requestedFront = MathF.Round(layout.Depth * 100f) > MathF.Round(selected[0].Anchor * 100f);
                                Assert.True(Passes(actual, selected[0], gpu, layout.Camera) == requestedFront,
                                    $"{context}: chosen owner changed anchor side (including option A equality)");
                            }
                            else { intact++; Assert.Equal(0, feasible); }
                            Assert.Equal(0, actual.BlockingMobile);
                        }
                        else
                        {
                            // The policy explicitly permits reporting an impossible placement. Such a
                            // result retains the old depth; it must never masquerade as a zero-split success.
                            blocked++;
                            Assert.False(AnyIntactPlacement(layout), $"{context}: false impossible");
                            Assert.Equal(0, feasible);
                            Assert.Equal(preferred, chosen);
                            Assert.Equal(EffectOrderDecision.ConflictImpossible, actual.Decision);
                            Assert.True(layout.Units.Any(u => u[0].Owner == actual.BlockingMobile
                                && u.Any(p => layout.Bounds.Intersects(p.Bounds))), $"{context}: missing blocker");
                            Assert.Equal(BitConverter.SingleToInt32Bits(expected.Depth), BitConverter.SingleToInt32Bits(actual.Depth));
                            Assert.Equal(expected.Key, actual.Key);
                        }
                    }
                    if (baseline.HasValue)
                        // A failed placement may name any encountered blocking witness. Its render
                        // output and chosen mobile, rather than that diagnostic witness, are policy.
                        Assert.True(BitConverter.SingleToInt32Bits(baseline.Value.Depth) == BitConverter.SingleToInt32Bits(actual.Depth)
                            && baseline.Value.Key == actual.Key && baseline.Value.Decision == actual.Decision
                            && baseline.Value.ChosenMobile == actual.ChosenMobile,
                            $"{context}: permutation changed {baseline.Value} to {actual}");
                    baseline ??= actual;
                }
            }
            if (index % 64 == 0)
                Assert.True(timer.Elapsed < TimeSpan.FromSeconds(30), $"Only {index}/{LayoutCount} layouts completed in {timer.Elapsed}");
        }
        // Prevent generator drift from silently eliminating the paths for which the oracle matters.
        // All frozen conflict layouts are now solvable. Dedicated scenery fixtures pin the
        // impossible path; requiring an old unresolved count here would preserve the bug.
        Assert.All(new[] { exact, conflicts, resolved, intact, attached, nearest,
            zeroKeys, maxKeys, decisions[(int)OldDecision.Unchanged], decisions[(int)OldDecision.Adjusted], decisions[(int)OldDecision.ClampBlocked] },
            count => Assert.True(count > 0));
        if (gpu)
        {
            Assert.True(windowZero > 0);
            Assert.True(windowOne > 0);
        }
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(30), $"Completed layouts exceeded bound: {timer.Elapsed}");
        output.WriteLine($"seed={Seed}, gpu={gpu}, layouts={LayoutCount}, permutations=4, enabled states=2, " +
            $"exact={exact}, old conflicts={conflicts}, resolved={resolved}, intact={intact}, blocked={blocked}, attached={attached}, nearest={nearest}, " +
            $"old enabled decisions=[{string.Join(",", decisions)}], key endpoints={zeroKeys}/{maxKeys}, " +
            $"window endpoints={windowZero}/{windowOne}, elapsed={timer.Elapsed}");
    }

    private static OldPiece Old(EffectOrderPiece p) => new(p.Bounds, p.Depth, p.TileX, p.Rank, p.Owner, p.Anchor);

    private static void AssertExact(OldResult expected, EffectOrderResult actual, string context)
    {
        Assert.True(BitConverter.SingleToInt32Bits(expected.Depth) == BitConverter.SingleToInt32Bits(actual.Depth)
            && expected.Key == actual.Key && (int)expected.Decision == (int)actual.Decision
            && actual.ChosenMobile == 0 && actual.BlockingMobile == 0,
            $"{context}: frozen={expected}, current={actual}, depth bits=" +
            $"{BitConverter.SingleToInt32Bits(expected.Depth):X8}/{BitConverter.SingleToInt32Bits(actual.Depth):X8}");
    }

    private static bool Passes(EffectOrderResult result, EffectOrderPiece p, bool gpu, uint camera) =>
        Oracle.Passes(new OldResult(result.Depth, result.Key, result.Ordered ? OldDecision.Adjusted : OldDecision.Unchanged), Old(p), gpu, camera);

    private static int ExpectedOwner(Layout layout) => layout.Units
        .Where(u => u.Any(p => layout.Bounds.Intersects(p.Bounds)))
        .OrderBy(u => u[0].Owner == layout.Attached ? 0 : 1)
        .ThenBy(u => Math.Pow((double)u[0].ScreenAnchor.X - layout.Anchor.X, 2)
            + Math.Pow((double)u[0].ScreenAnchor.Y - layout.Anchor.Y, 2))
        .ThenBy(u => (uint)u[0].Owner).First()[0].Owner;

    // Independent exhaustive conflict oracle. It uses the frozen key/window predicates but
    // enumerates signed camera-relative endpoints directly, never its single-unit resolver.
    private static IEnumerable<EffectOrderPiece[]> Candidates(Layout layout) => layout.Units
        .Where(u => u.Any(p => layout.Bounds.Intersects(p.Bounds)))
        .OrderBy(u => u[0].Owner == layout.Attached ? 0 : 1)
        .ThenBy(u => Math.Pow((double)u[0].ScreenAnchor.X - layout.Anchor.X, 2)
            + Math.Pow((double)u[0].ScreenAnchor.Y - layout.Anchor.Y, 2)).ThenBy(u => (uint)u[0].Owner);

    private static bool Whole(Layout layout, OldResult legacy, OldResult packed) => Candidates(layout).All(unit =>
    {
        bool side = Oracle.Passes(legacy, Old(unit[0]), false, layout.Camera);
        return unit.All(p => Oracle.Passes(legacy, Old(p), false, layout.Camera) == side
            && Oracle.Passes(packed, Old(p), true, layout.Camera) == side);
    });

    private static bool Endpoint(Layout layout, EffectOrderPiece[] unit, bool front)
    {
        var scalar = front ? unit.MaxBy(p => p.Depth) : unit.MinBy(p => p.Depth);
        var ordered = unit.OrderBy(p => unchecked((int)(Oracle.Key(p.Depth, p.TileX, p.Rank) - layout.Camera))).ToArray();
        var packedEnd = front ? ordered[^1] : ordered[0];
        uint key = Oracle.Key(packedEnd.Depth, packedEnd.TileX, packedEnd.Rank);
        uint moved = front ? unchecked(key + 1) : unchecked(key - 1);
        var legacy = new OldResult((MathF.Round(scalar.Depth * 100) + (front ? 1 : -1)) / 100,
            0, OldDecision.Adjusted);
        var packed = new OldResult(0, moved, OldDecision.Adjusted);
        if (front && Oracle.Window(moved, layout.Camera) >= Oracle.Window(key, layout.Camera)) return false;
        if (unit.Any(p => Oracle.Passes(legacy, Old(p), false, layout.Camera) != front
            || Oracle.Passes(packed, Old(p), true, layout.Camera) != front)) return false;
        var scalarEndpoint = new OldResult(scalar.Depth, 0, OldDecision.Adjusted);
        var keyEndpoint = new OldResult(0, key, OldDecision.Adjusted);
        foreach (var obstacle in layout.Scenery.Where(p => layout.Bounds.Intersects(p.Bounds)))
            if (Oracle.Passes(scalarEndpoint, Old(obstacle), false, layout.Camera) != Oracle.Passes(legacy, Old(obstacle), false, layout.Camera)
                || Oracle.Passes(keyEndpoint, Old(obstacle), true, layout.Camera) != Oracle.Passes(packed, Old(obstacle), true, layout.Camera)) return false;
        return Whole(layout, legacy, packed);
    }

    private static int ExpectedFeasibleOwner(Layout layout) => Candidates(layout)
        .FirstOrDefault(unit => Endpoint(layout, unit,
            MathF.Round(layout.Depth * 100) > MathF.Round(unit[0].Anchor * 100)))?[0].Owner ?? 0;

    private static bool AnyIntactPlacement(Layout layout)
    {
        var original = new OldResult(layout.Depth, Oracle.Key(layout.Depth, layout.TileX, 7), OldDecision.Unchanged);
        if (Whole(layout, original, original)) return true;
        return Candidates(layout).Any(unit => Endpoint(layout, unit, false) || Endpoint(layout, unit, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExhaustiveConflictEndpointsRejectFalseImpossibleIncludingWrappedLayouts(bool gpu)
    {
        var bounds = new Rectangle(0, 0, 80, 140);
        var random = new Random(0xF1681);
        int impossible = 0, nearest = 0, intact = 0;
        for (int sample = 0; sample < 192; sample++)
        {
            float shift = sample % 3 == 0 ? -202 : 0;
            int count = random.Next(2, 9);
            var units = Enumerable.Range(1, count).Select(owner => new[]
            {
                new EffectOrderPiece(bounds, shift + (owner == count ? 199 : 200), 100, 7,
                    owner, shift + (owner == count ? 198 : 203), new Point(owner, 0)),
                new EffectOrderPiece(bounds, shift + (owner == count ? 201 : 202), 100, 7,
                    owner, shift + (owner == count ? 198 : 203), new Point(owner, 0))
            }).ToArray();
            if (sample % 4 == 2)
                units[0] = units[0].Select(p => p with { Anchor = shift + 198, Depth = p.Depth + 3 }).ToArray();
            EffectOrderPiece[] scenery = sample % 4 == 1 ?
            [
                new(bounds, shift + 199, 100, 7, 0, 0),
                new(bounds, shift + 202.01f, 100, 7, 0, 0),
                new(bounds, shift + 202, 101, 0, 0, 0)
            ] : [];
            var layout = new Layout(bounds, shift + 201.5f, 100, units, scenery, 0, 1, default);
            var strips = units.SelectMany(u => u).ToArray();
            var frozen = Oracle.Resolve(bounds, layout.Depth, 100, strips.Select(Old).ToArray(),
                scenery.Select(Old).ToArray(), true, gpu, 0);
            if (frozen.Decision != OldDecision.MultiMobileConflict) continue;
            var result = EffectMobileOrder.Resolve(bounds, layout.Depth, 100, strips, scenery, true, gpu, 0, 1);
            int feasible = ExpectedFeasibleOwner(layout);
            if (feasible != 0)
            {
                nearest++;
                Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
                Assert.Equal(feasible, result.ChosenMobile);
            }
            else if (AnyIntactPlacement(layout))
            {
                intact++;
                Assert.Equal(EffectOrderDecision.ConflictResolvedIntact, result.Decision);
            }
            else
            {
                impossible++;
                Assert.Equal(EffectOrderDecision.ConflictImpossible, result.Decision);
            }
        }
        Assert.True(nearest > 0 && intact > 0 && impossible > 0,
            $"nearest={nearest} intact={intact} impossible={impossible}");
    }

    private static void AssertContiguousOwners(EffectOrderPiece[] pieces)
    {
        var seen = new HashSet<int>();
        int previous = 0;
        foreach (var piece in pieces)
        {
            Assert.NotEqual(0, piece.Owner);
            if (piece.Owner != previous) Assert.True(seen.Add(piece.Owner), "Owner appeared in disjoint runs");
            previous = piece.Owner;
        }
    }

    private static Layout Generate(Random rng, int index)
    {
        int family = index % 16;
        int tx = rng.Next(-12, 13), ty = rng.Next(-12, 13);
        // Alternate radius-zero and scattered effect positions; all rectangles are draw-space.
        int sx = index % 2 == 0 ? 0 : (tx - ty) * 22;
        int sy = index % 2 == 0 ? 0 : (tx + ty) * 22;
        var bounds = new Rectangle(sx - 20, sy - 70, 40, 80);
        var outside = new Rectangle(sx + 2000, sy + 2000, 10, 10);
        float center = index % 2 == 0 ? 202.28f : 2951.28f + tx + ty;
        if (family == 12) center = -2.50f; // D+bias=0, tile/rank=0: packed key zero.
        if (family == 13) center = -2.51f; // D+bias=-1, tile/rank=127: packed key uint.MaxValue.
        int tile = family == 12 ? 0 : family == 13 ? 15 : rng.Next(-32, 4096);
        float depth = family switch
        {
            3 or 6 or 11 => center + 5,
            4 => center,
            14 => center + .005f, // Midpoint rounding in the actual float domain.
            _ => center - .49f
        };
        int count = family == 0 ? 0 : family is 2 or 3 or 4 or 10 or 11 or 12 or 13 ? 1 : rng.Next(2, 6);
        var units = new EffectOrderPiece[count][];
        for (int mobile = 0; mobile < count; mobile++)
        {
            int owner = mobile % 2 == 0 ? mobile + 1 : unchecked((int)(0x80000000u + (uint)mobile));
            bool relevant = family != 1 && (mobile < 2 || rng.Next(3) != 0);
            float anchor = family switch
            {
                6 => center - 5,
                7 or 8 or 15 => mobile % 2 == 0 ? center : center - 3,
                _ => center
            };
            float low = family is 7 or 8 or 15 ? center - 2 + mobile * 3 : center - 2;
            float high = family is 7 or 8 or 15 ? low + 2 : center;
            if (family is 12 or 13) low = high = center;
            int parts = family is 12 or 13 ? 1 : rng.Next(2, 11);
            // Same-depth compatible envelopes use a common tile/rank tie. Mixing their low key
            // bits can make the frozen scalar resolver's unused key clamp throw (no returned result
            // to compare). Other families vary tile/rank, with a fixed tile per mobile as collected.
            bool tied = family is 5 or 6 or 9 or 10 or 11 or 12 or 13 or 14;
            int pieceTile = tied ? tile : tile + rng.Next(-1, 2);
            // Composite body, mount and equipment layers share one anchor but have independent
            // strip bounds. The extremal pieces often miss the effect, exposing relevance regressions.
            var screenAnchor = family == 8 ? new Point(sx + (mobile % 2 == 0 ? -10 : 10), sy)
                : new Point(sx + rng.Next(-80, 81), sy + rng.Next(-80, 81));
            units[mobile] = new EffectOrderPiece[parts];
            for (int part = 0; part < parts; part++)
            {
                float pieceDepth = part == 0 ? low : part == parts - 1 ? high : rng.Next(2) == 0 ? low : high;
                var rect = relevant && (part == 0 || rng.Next(3) == 0)
                    ? new Rectangle(sx - rng.Next(1, 35), sy - rng.Next(1, 70), rng.Next(36, 100), rng.Next(71, 140)) : outside;
                int rank = family == 12 ? 0 : tied ? 7 : rng.Next(-1, 9);
                units[mobile][part] = new(rect, pieceDepth, pieceTile, rank, owner, anchor, screenAnchor);
            }
        }
        var scenery = new List<EffectOrderPiece>();
        foreach (var unit in units)
        {
            // Exercise both closed endpoints and both one-quantum gaps, tile/rank ties,
            // overlapping and irrelevant scenery, without depending on the current resolver.
            if (family is 10 or 11 || rng.Next(3) == 0)
            foreach (float d in new[] { unit.Min(p => p.Depth), unit.Min(p => p.Depth) - .01f,
                unit.Max(p => p.Depth), unit.Max(p => p.Depth) + .01f })
                scenery.Add(new(family is 10 or 11 || rng.Next(2) == 0 ? bounds : outside,
                    d, tile, 7, 0, 0));
        }
        uint camera = family == 9 ? unchecked(Oracle.Key(center, tile, 7) + (index / 16 % 2 == 0 ? 0x01000000u : 0xFF000000u))
            : Oracle.Key(center, tile, 7);
        int source = count == 0 ? 0 : (index / 16 % 4) switch
        {
            0 => units[0][0].Owner,
            1 => units[^1][0].Owner,
            2 => 123456789, // A source outside the overlapping units must defer to proximity.
            _ => 0
        };
        return new(bounds, depth, tile, units, scenery.ToArray(), camera, source,
            family == 15 ? new Point(int.MinValue, int.MaxValue) : new Point(sx, sy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductionCollectorsAppendEachCompleteCompositeInOneOwnerRun(bool gpu)
    {
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, 0);
        try
        {
            for (int owner = 1; owner <= 5; owner++)
            {
                int parts = owner * 3;
                if (gpu)
                {
                    var entries = Enumerable.Range(0, parts).Select(i => new SpriteInstance
                    {
                        X = i * 4, Y = i * 2, Whf = SpriteInstance.PackWhf(40, 80, 0),
                        Depth = Oracle.Key(200.28f + i * 2, 100, 7)
                    }).ToArray();
                    frame.CollectGpu(entries, 0, 0, owner, 100, 200.28f);
                }
                else
                {
                    var entries = Enumerable.Range(0, parts).Select(i => new MobileFrameCache.LegacyEntry
                    {
                        Kind = 1, Add = i * 2, Source = new Rectangle(0, 0, 40, 80), Hue = Vector3.One
                    }).ToArray();
                    frame.CollectLegacy(entries, 0, 0, owner, 100, 199.28f);
                }
            }
            var pieces = frame.Strips.ToArray();
            AssertContiguousOwners(pieces);
            Assert.Equal(45, pieces.Length);
            for (int owner = 1; owner <= 5; owner++) Assert.Equal(owner * 3, pieces.Count(p => p.Owner == owner));
        }
        finally
        {
            EffectMobileFrame.End();
        }
    }
}
