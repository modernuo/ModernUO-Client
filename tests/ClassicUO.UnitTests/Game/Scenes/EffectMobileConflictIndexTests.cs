using System;
using System.Diagnostics;
using System.Linq;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileConflictIndexTests
{
    [Fact]
    public void IndexedWholeSidesMatchEveryRawPieceAcrossWrapSaturationAndEquality()
    {
        var random = new Random(0x1681);
        var bounds = new Rectangle(0, 0, 80, 140);
        var outside = new Rectangle(1000, 1000, 10, 10);
        var index = new EffectConflictIndex();
        for (int layout = 0; layout < 256; layout++)
        {
            var strips = Enumerable.Range(1, random.Next(2, 40)).SelectMany(owner =>
                Enumerable.Range(0, random.Next(1, 9)).Select(part => new EffectOrderPiece(
                    part == 0 ? bounds : outside, random.Next(-600, 601) / 100f,
                    random.Next(-32, 4096), random.Next(8), owner, 0))).ToArray();
            uint camera = (layout % 4) switch { 0 => 0u, 1 => 0x80000000u, 2 => 0x01000000u, _ => 0xff000000u };
            index.Invalidate();
            index.Ensure(strips, bounds, camera);
            foreach (var piece in strips)
            for (int step = -1; step <= 1; step++)
            {
                var legacy = new EffectOrderResult(piece.Depth + step * .01f, 0, EffectOrderDecision.ConflictResolvedIntact);
                var packed = legacy with { Key = unchecked(EffectMobileOrder.Key(piece.Depth, piece.TileX, piece.Rank) + (uint)step) };
                bool expected = strips.GroupBy(p => p.Owner).All(unit =>
                {
                    bool side = EffectMobileOrder.Passes(legacy, unit.First(), false, camera);
                    return unit.All(p => EffectMobileOrder.Passes(legacy, p, false, camera) == side
                        && EffectMobileOrder.Passes(packed, p, true, camera) == side);
                });
                Assert.Equal(expected, index.WholeAndSameSides(legacy, packed, camera, out int blocker));
                Assert.Equal(expected, blocker == 0);
            }
        }
    }
    [Theory]
    [InlineData(false, 128)]
    [InlineData(true, 128)]
    [InlineData(false, 129)]
    [InlineData(true, 129)]
    [InlineData(false, 1800)]
    [InlineData(true, 1800)]
    public void AdversarialFrameRebuildAndConflictSearchAllocateNothing(bool gpu, int owners)
    {
        var bounds = new Rectangle(0, 0, 80, 140);
        var pieces = Enumerable.Range(1, owners).SelectMany(owner =>
        {
            bool last = owner == owners;
            var piece = new EffectOrderPiece(bounds, last ? 199 : 200, 100, 7, owner,
                last ? 198 : 203, new Point(owner, 0));
            return new[] { piece, piece with { Depth = last ? 201 : 202 } };
        }).ToArray();
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, 0);
        typeof(EffectMobileFrame).GetField("_strips", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(frame, pieces);
        typeof(EffectMobileFrame).GetField("_stripCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(frame, pieces.Length);
        try
        {
            for (int warm = 0; warm < 64; warm++)
            {
                frame.Generation++;
                frame.Resolve(bounds, 201.5f, 100, true, gpu, 1);
            }
            long start = 0;
            int intact = default;
            long allocated = AllocationAssert.AtMost(0, () =>
            {
                start = Stopwatch.GetTimestamp();
                intact = 0;
                for (int pass = 0; pass < 4; pass++)
                {
                    frame.Generation++;
                    for (int e = 0; e < 250; e++)
                        intact += frame.Resolve(bounds, 201.5f, 100, true, gpu, 1).Decision == EffectOrderDecision.ConflictResolvedIntact ? 1 : 0;
                }
            });
            Assert.Equal(1000, intact);
            Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(30));
            Assert.Equal(0, allocated);
        }
        finally { EffectMobileFrame.End(); }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedQueryResortsCandidatesWhenAttachmentOrEffectAnchorChanges(bool gpu)
    {
        var bounds = new Rectangle(0, 0, 80, 140);
        EffectOrderPiece[] pieces =
        [
            new(bounds, 200, 100, 7, 1, 198, new Point(1, 0)),
            new(bounds, 202, 100, 7, 1, 198, new Point(1, 0)),
            new(bounds, 204, 100, 7, 2, 208, new Point(2, 0)),
            new(bounds, 206, 100, 7, 2, 208, new Point(2, 0))
        ];
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, 0);
        typeof(EffectMobileFrame).GetField("_strips", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(frame, pieces);
        typeof(EffectMobileFrame).GetField("_stripCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(frame, pieces.Length);
        try
        {
            foreach (var request in new[] { (0, Point.Zero, 1), (2, Point.Zero, 2), (0, new Point(3, 0), 2), (0, Point.Zero, 1) })
            {
                var result = frame.Resolve(bounds, 203, 100, true, gpu, request.Item1, request.Item2);
                Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
                Assert.Equal(request.Item3, result.ChosenMobile);
            }
        }
        finally { EffectMobileFrame.End(); }
    }

}
