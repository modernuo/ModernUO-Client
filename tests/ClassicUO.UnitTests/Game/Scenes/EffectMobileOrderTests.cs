using System;
using System.Diagnostics;
using System.Reflection;
using ClassicUO.Game.Scenes;
using ClassicUO.Game;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileOrderTests
{
    private static readonly Rectangle Bounds = new(0, 0, 40, 80);
    private static EffectOrderPiece Piece(float d, int owner = 1, int x = 100) => new(Bounds, d, x, 7, owner, 202.28f);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void ThousandEffectsInDenseMobileFrameCompleteWithinBound(bool gpu, bool scattered, bool enabled)
    {
        var frame = new EffectMobileFrame();
        // Pre-size fixture storage without consuming a process-wide LargeBufferPool lifetime type slot.
        typeof(EffectMobileFrame).GetField("_strips", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(frame, new EffectOrderPiece[14400]);
        bool? previous = EffectMobileOrder.OverrideForTests;
        frame.Begin(gpu, BakeJob.CameraDepthKey(200));
        try
        {
            EffectMobileOrder.OverrideForTests = enabled;
            // Like the stalled dense scene: ~1800 mobiles, each with body/equipment strips.
            for (int mobile = 0; mobile < 1800; mobile++)
            {
                int tx = mobile % 45 - 22, ty = mobile / 45 - 20;
                int x = (tx - ty) * 22, y = (tx + ty) * 22;
                float depth = 200.28f + tx + ty;
                if (gpu)
                {
                    var entries = new SpriteInstance[8];
                    for (int part = 0; part < entries.Length; part++)
                        entries[part] = new SpriteInstance { X = (short)x, Y = (short)y,
                            Whf = SpriteInstance.PackWhf(80, 160, 0),
                            Depth = EffectMobileOrder.Key(depth + part * 2, 100 + tx, 7) };
                    frame.CollectGpu(entries, 0, 0, mobile + 1, 100 + tx, depth);
                }
                else
                {
                    var entries = new MobileFrameCache.LegacyEntry[8];
                    for (int part = 0; part < entries.Length; part++)
                        entries[part] = new() { Kind = 1, Add = part * 2,
                            Source = new Rectangle(0, 0, 80, 160), Hue = Vector3.One };
                    frame.CollectLegacy(entries, x, y, mobile + 1, 100 + tx, depth - 1);
                }
            }
            Assert.Equal(14400, frame.Strips.Length);
            var timer = Stopwatch.StartNew();
            // Bound the cold pass too; measure allocations after all paths have warmed.
            for (int pass = 0; pass < 2; pass++)
            {
                timer.Restart();
                int changed = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int effect = 0; effect < 1000; effect++)
                {
                    int tx = scattered ? effect % 25 - 12 : 0;
                    int ty = scattered ? effect / 25 % 25 - 12 : 0;
                    var result = frame.Apply(new Rectangle((tx - ty) * 22, (tx + ty) * 22, 40, 80),
                        199.79f + tx + ty, 100 + tx);
                    if (result.Decision != EffectOrderDecision.Unchanged) changed++;
                    // Check inside the loop so the unfixed regression fails without finishing the slow batch.
                    if (timer.Elapsed >= TimeSpan.FromSeconds(5))
                        Assert.Fail($"Only {effect + 1}/1000 effects completed in {timer.Elapsed}");
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(enabled ? 1000 : 0, changed);
                if (pass != 0) Assert.Equal(0, allocated);
            }
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileOrder.OverrideForTests = previous;
        }
    }

    [Fact]
    public void OrderedEffectMarkerDoesNotAliasOtherCornerLayouts()
    {
        var effect = new SpriteInstance { Corners = SpriteInstance.EffectOrderedDepth };
        Assert.True(effect.HasEffectOrderedDepth);
        foreach (uint flag in new[] { SpriteInstance.FlagZTest, SpriteInstance.FlagLit, SpriteInstance.FlagIndexed,
            SpriteInstance.FlagDeform, SpriteInstance.FlagStretch })
        {
            effect.Whf = SpriteInstance.PackWhf(40, 80, flag);
            Assert.False(effect.HasEffectOrderedDepth);
        }
        effect.Whf = SpriteInstance.PackWhf(40, 80, 0);
        effect.Light = SpriteInstance.LightGeoMobile;
        Assert.False(effect.HasEffectOrderedDepth);
        effect.Light = 0;
        effect.Corners |= SpriteInstance.ZGeoTile << 16;
        Assert.False(effect.HasEffectOrderedDepth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BehindUsesOnlyOneQuantumAndSwitchOffKeepsSplit(bool gpu)
    {
        EffectOrderPiece[] strips = [Piece(200.28f), Piece(202.28f)];
        var off = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, strips, [], false, gpu, 0);
        Assert.Equal(201.79f, off.Depth);
        var on = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, strips, [], true, gpu, 0);
        Assert.Equal(EffectOrderDecision.Adjusted, on.Decision);
        Assert.False(EffectMobileOrder.Passes(on, strips[0], gpu, 0));
        Assert.False(EffectMobileOrder.Passes(on, strips[1], gpu, 0));
        if (!gpu) Assert.Equal(200.27f, on.Depth);
        else Assert.Equal(EffectMobileOrder.Key(200.28f, 100, 7) - 1, on.Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllNeighbourAnchorsAndEqualityGiveOneMobileVerdict(bool gpu)
    {
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            float anchor = 202.28f + dx + dy;
            EffectOrderPiece[] strips = [Piece(anchor - 2) with { Anchor = anchor }, Piece(anchor) with { Anchor = anchor }];
            var r = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, strips, [], true, gpu, 0);
            bool expected = dx + dy < 0;
            foreach (var strip in strips) Assert.Equal(expected, EffectMobileOrder.Passes(r, strip, gpu, 0));
        }
        EffectOrderPiece[] tie = [Piece(200.28f), Piece(202.28f)];
        var equal = EffectMobileOrder.Resolve(Bounds, 202.28f, 100, tie, [], true, gpu, 0);
        Assert.All(tie, s => Assert.False(EffectMobileOrder.Passes(equal, s, gpu, 0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneryAtBoundaryBlocksAndConflictKeepsEveryMobileWhole(bool gpu)
    {
        EffectOrderPiece[] strips = [Piece(200.28f), Piece(202.28f)];
        EffectOrderPiece[] scenery = [Piece(200.28f, 0)];
        var blocked = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, strips, scenery, true, gpu, 0);
        Assert.Equal(EffectOrderDecision.ClampBlocked, blocked.Decision);
        Assert.Equal(201.79f, blocked.Depth);
        EffectOrderPiece[] two = [Piece(200.28f), Piece(202.28f), Piece(201.28f, 2) with { Anchor = 200.28f }, Piece(203.28f, 2) with { Anchor = 200.28f }];
        var conflict = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, two, [], true, gpu, 0);
        Assert.NotEqual(EffectOrderDecision.MultiMobileConflict, conflict.Decision);
        Assert.All(two, s => Assert.False(EffectMobileOrder.Passes(conflict, s, gpu, 0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RelevantUnitIncludesItsNonIntersectingPartsAndSkipsOtherUnits(bool gpu)
    {
        var outside = new Rectangle(1000, 1000, 40, 80);
        EffectOrderPiece[] strips = [Piece(200.28f), Piece(202.28f) with { Bounds = outside },
            Piece(200.28f, 2) with { Bounds = outside }, Piece(202.28f, 2),
            Piece(201.28f, 3) with { Bounds = outside, Anchor = 200.28f }];
        var result = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, strips, [], true, gpu, 0);
        Assert.Equal(EffectOrderDecision.Adjusted, result.Decision);
        Assert.Equal(gpu ? EffectMobileOrder.Key(200.28f, 100, 7) - 1 : EffectMobileOrder.Key(200.27f, 100, 7), result.Key);
        Assert.False(EffectMobileOrder.Passes(result, strips[0], gpu, 0));
        Assert.False(EffectMobileOrder.Passes(result, strips[1], gpu, 0));
        Assert.False(EffectMobileOrder.Passes(result, strips[2], gpu, 0));
        Assert.False(EffectMobileOrder.Passes(result, strips[3], gpu, 0));
    }

    [Fact]
    public void GpuFrontCorrectsTileTieAndSaturatedBehindIsBlocked()
    {
        EffectOrderPiece[] strips = [Piece(200.28f, x: 111), Piece(202.28f, x: 111)];
        var front = EffectMobileOrder.Resolve(Bounds, 203, 96, strips, [], true, true, 0);
        Assert.Equal(EffectMobileOrder.Key(202.28f, 111, 7) + 1, front.Key);
        Assert.All(strips, s => Assert.True(EffectMobileOrder.Passes(front, s, true, 0)));
        var blocked = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, strips, [], true, true, uint.MaxValue / 2);
        Assert.Equal(EffectOrderDecision.ClampBlocked, blocked.Decision);
    }

    [Fact]
    public void FrontQuantumCannotCrossSceneryTie()
    {
        EffectOrderPiece[] strips = [Piece(200.28f), Piece(202.28f)];
        var front = EffectMobileOrder.Resolve(Bounds, 203, 100, strips, [], true, false, 0);
        Assert.Equal(202.29f, front.Depth);
        var blocked = EffectMobileOrder.Resolve(Bounds, 203, 100, strips, [Piece(202.29f, 0)], true, false, 0);
        Assert.Equal(EffectOrderDecision.ClampBlocked, blocked.Decision);
        Assert.Equal(203, blocked.Depth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedMidStepUsesCurrentBaseAnchorAndKeepsWorldStrips(bool gpu)
    {
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, BakeJob.CameraDepthKey(200));
        if (gpu)
        {
            var cache = new MobileFrameCache { Count = 2 };
            for (int i = 0; i < 2; i++)
            {
                cache.Entries[i].Kind = 1;
                cache.Entries[i].Add = i * 2;
                cache.Entries[i].Instance = new SpriteInstance { Whf = SpriteInstance.PackWhf(40, 80, 0) };
            }
            var extract = new MobileSpriteExtract(null);
            extract.Begin(null, 0, 0);
            extract.Replay(cache, 0, 0, 199.28f, 100, 0, 0, 0); // warm geometry before the step
            extract.Clear();
            extract.Replay(cache, 0, 0, 201.28f, 100, 0, 0, 0); // same frame, new draw depth tile
            frame.CollectGpu(extract.Instances, 0, 0, 1, 100, 202.28f);
            Assert.Equal(EffectMobileOrder.Key(202.28f, 100, 7), extract.Instances[0].Depth);
        }
        else
        {
            MobileFrameCache.LegacyEntry[] entries =
            [
                new() { Kind = 1, Add = 0, Source = Bounds, Hue = Vector3.One },
                new() { Kind = 1, Add = 2, Source = Bounds, Hue = Vector3.One }
            ];
            frame.CollectLegacy(entries, 0, 0, 1, 100, 201.28f);
        }
        Assert.Equal(202.28f, frame.Strips[0].Anchor);
        Assert.Equal(202.28f, frame.Strips[0].Depth);
        Assert.Equal(204.28f, frame.Strips[1].Depth);
        var result = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, frame.Strips, [], true, gpu, frame.CameraKey);
        foreach (ref readonly var strip in frame.Strips) Assert.False(EffectMobileOrder.Passes(result, strip, gpu, frame.CameraKey));
        EffectMobileFrame.Current = null;
    }
}
