using System;
using System.Linq;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;
#if CUO_DEVTOOLS
using ClassicUO.OrderDiagnostics;
#endif

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileConflictFallbackTests
{
    private static readonly Rectangle Bounds = new(0, 0, 80, 140);
    private static readonly Rectangle Outside = new(1000, 1000, 20, 20);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedBatchNextPairFallsBackToNextMobileWithoutSplitting(bool gpu)
    {
        // bench-001650, 01:55:28, lines 2078/2080: all logged strips, including misses.
        // Rectangles were not logged; preserve overlap flags. Draw anchors are relative tile
        // projections from the logged effect (1226,1727,0); attachment explicitly pins preference.
        EffectOrderPiece[] pieces =
        [
            new(Bounds, 2952.28f, 1226, 7, 427263, 2952.28f, new Point(66, -66)),
            new(Bounds, 2954.28f, 1226, 7, 427263, 2952.28f, new Point(66, -66)),
            new(Outside, 2952.28f, 1226, 7, 427263, 2952.28f, new Point(66, -66)),
            new(Outside, 2952.28f, 1226, 7, 427263, 2952.28f, new Point(66, -66)),
            new(Outside, 2952.28f, 1226, 7, 427263, 2952.28f, new Point(66, -66)),
            new(Outside, 2952.28f, 1226, 7, 427263, 2952.28f, new Point(66, -66)),
            new(Bounds, 2953.29f, 1227, 7, 304326, 2953.29f, new Point(88, -48)),
            new(Bounds, 2955.29f, 1227, 7, 304326, 2953.29f, new Point(88, -48)),
            new(Outside, 2953.29f, 1227, 7, 304326, 2953.29f, new Point(88, -48)),
            new(Outside, 2953.29f, 1227, 7, 304326, 2953.29f, new Point(88, -48)),
            new(Outside, 2953.29f, 1227, 7, 304326, 2953.29f, new Point(88, -48))
        ];
        uint camera = BakeJob.CameraDepthKey(2950);
        foreach (int source in new[] { 0, 427263 })
        foreach (var input in new[] { pieces, pieces.Skip(6).Concat(pieces.Take(6)).ToArray() })
        {
            var result = EffectMobileOrder.Resolve(Bounds, 2954.79f, 1226, input, [], true, gpu, camera, source);
            Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
            Assert.Equal(304326, result.ChosenMobile);
            Assert.Equal(0, result.BlockingMobile);
            if (gpu) Assert.Equal(37859808u, result.Key);
            else Assert.Equal(2955.30f, result.Depth);
            AssertIntactAndParity(input, [], 2954.79f, 1226, result, gpu, camera, source);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 10)]
    [InlineData(true, 10)]
    public void WrappedRequestedEndpointKeepsFeasiblePreferredOwner(bool gpu, int attached)
    {
        EffectOrderPiece[] pieces =
        [
            new(Bounds, -3, 100, 7, 10, -4, new Point(1, 0)),
            new(Bounds, -1, 100, 7, 10, -4, new Point(1, 0)),
            new(Bounds, -4, 100, 7, 20, 0, new Point(2, 0)),
            new(Bounds, -2.6f, 100, 7, 20, 0, new Point(2, 0))
        ];
        var result = EffectMobileOrder.Resolve(Bounds, -1.5f, 100, pieces, [], true, gpu, 0, attached);
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
        Assert.Equal(10, result.ChosenMobile);
        if (gpu) Assert.Equal(19240u, result.Key);
        else Assert.Equal(-.99f, result.Depth);
        AssertIntactAndParity(pieces, [], -1.5f, 100, result, gpu, 0, attached);
    }

    private static EffectOrderPiece[] Interleaved() =>
    [
        new(Bounds, 200, 100, 7, 10, 203, new Point(1, 0)),
        new(Outside, 202, 100, 7, 10, 203, new Point(1, 0)),
        new(Bounds, 199, 100, 7, 20, 198, new Point(2, 0)),
        new(Outside, 201, 100, 7, 20, 198, new Point(2, 0))
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PackedKeyWrapDoesNotMakeAnAvailableIntactEndpointImpossible(bool gpu)
    {
        EffectOrderPiece[] pieces =
        [
            new(Bounds, -3, 100, 7, 10, 0), new(Outside, -1, 100, 7, 10, 0),
            new(Bounds, -2.7f, 100, 7, 20, -3), new(Outside, -1.2f, 100, 7, 20, -3)
        ];
        var result = EffectMobileOrder.Resolve(Bounds, -1.5f, 100, pieces, [], true, gpu, 0, 10);
        // This intact behind endpoint is also owner 10's requested side. Signed feasibility
        // must accept it during the preferred-candidate phase, before generic fallback.
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
        Assert.Equal(10, result.ChosenMobile);
        if (gpu) Assert.Equal(4294960934u, result.Key);
        else Assert.Equal(-3.01f, result.Depth);
        AssertIntactAndParity(pieces, [], -1.5f, 100, result, gpu, 0, 10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoreThan128OverlappingOwnersStillConsiderEveryCandidateAndWholeUnit(bool gpu)
    {
        var simple = Interleaved();
        var pieces = Enumerable.Range(0, 129).SelectMany(i => simple.Take(2)
            .Select(p => p with { Owner = 10 + i, ScreenAnchor = new Point(i + 1, 0) }))
            .Concat(simple.Skip(2).Select(p => p with { Owner = 1000, ScreenAnchor = new Point(200, 0) })).ToArray();
        // Every behind endpoint of the first 129 owners splits the final owner; its preferred
        // front endpoint splits all preceding owners. Overflow must still reach intact fallback.
        var result = EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, [], true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedIntact, result.Decision);
        Assert.Equal(10, result.ChosenMobile);
        AssertIntactAndParity(pieces, [], 201.5f, 100, result, gpu, 0, 10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothPreferredSidesSplitAnotherMobileSoUseIntactEndpoint(bool gpu)
    {
        var pieces = Interleaved();
        var result = EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, [], true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedIntact, result.Decision);
        Assert.True(result.Ordered);
        AssertIntactAndParity(pieces, [], 201.5f, 100, result, gpu, 0, 10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneryBlockedAttachedEndpointTriesNextNearestCandidate(bool gpu)
    {
        EffectOrderPiece[] pieces =
        [
            new(Bounds, 200, 100, 7, 10, 202, new Point(100, 0)),
            new(Bounds, 202, 100, 7, 10, 202, new Point(100, 0)),
            new(Bounds, 201, 100, 7, 20, 200, new Point(1, 0)),
            new(Bounds, 203, 100, 7, 20, 200, new Point(1, 0)),
            new(Bounds, 204, 100, 7, 30, 200, new Point(2, 0))
        ];
        EffectOrderPiece[] scenery = [new(Bounds, 200, 100, 7, 0, 0)];
        var result = EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, scenery, true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
        Assert.Equal(20, result.ChosenMobile);
        AssertIntactAndParity(pieces, scenery, 201.5f, 100, result, gpu, 0, 10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AlreadyIntactOriginalRetainsSubmittedOrderWithoutSceneryCrossing(bool gpu)
    {
        EffectOrderPiece[] pieces =
        [
            new(Bounds, 200, 100, 7, 10, 206), new(Outside, 202, 100, 7, 10, 206),
            new(Bounds, 201, 100, 7, 20, 206), new(Outside, 203, 100, 7, 20, 206)
        ];
        EffectOrderPiece[] scenery = [new(Bounds, 200, 100, 7, 0, 0), new(Bounds, 204, 100, 7, 0, 0)];
        var original = EffectMobileOrder.Resolve(Bounds, 205, 100, pieces, scenery, false, gpu, 0, 10);
        var result = EffectMobileOrder.Resolve(Bounds, 205, 100, pieces, scenery, true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedIntact, result.Decision);
        Assert.Equal(205f, result.Depth);
        Assert.Equal(gpu ? 2656127u : 2656039u, result.Key);
        AssertIntactAndParity(pieces, scenery, 205, 100, result, gpu, 0, 10);
#if CUO_DEVTOOLS
        Assert.Equal(0, OrderInvariantRules.Crossings(pieces, scenery, 10, Bounds, original, result, gpu, 0));
#endif
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WrappedFrontGapChecksSceneryAgainstTheActualCameraRelativeEndpoint(bool gpu)
    {
        EffectOrderPiece[] pieces =
        [
            new(Bounds, -2.53f, 15, 7, 10, 0), new(Outside, -2.51f, 15, 7, 10, 0),
            new(Bounds, -2.54f, 15, 7, 20, -3), new(Outside, -2.52f, 15, 7, 20, -3)
        ];
        EffectOrderPiece[] scenery = [new(Bounds, -2.52f, 15, 7, 0, 0)];
        var original = EffectMobileOrder.Resolve(Bounds, -2.525f, 15, pieces, scenery, false, gpu, 0, 10);
        var result = EffectMobileOrder.Resolve(Bounds, -2.525f, 15, pieces, scenery, true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedIntact, result.Decision);
        if (gpu) Assert.Equal(0u, result.Key);
        else Assert.Equal(-2.50f, result.Depth);
        AssertIntactAndParity(pieces, scenery, -2.525f, 15, result, gpu, 0, 10);
#if CUO_DEVTOOLS
        Assert.Equal(0, OrderInvariantRules.Crossings(pieces, scenery, 10, Bounds, original, result, gpu, 0));
#endif
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneryBlocksEveryIntactRegionSoReportImpossibleAndKeepOriginal(bool gpu)
    {
        var pieces = Interleaved();
        // Union of envelopes is [199,202]. Both exterior gaps are blocked, in each renderer.
        EffectOrderPiece[] scenery =
        [
            new(Bounds, 199, 100, 7, 0, 0),
            new(Bounds, 202.01f, 100, 7, 0, 0),
            new(Bounds, 202, 101, 0, 0, 0)
        ];
        var result = EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, scenery, true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictImpossible, result.Decision);
        Assert.False(result.Ordered);
        Assert.Equal(201.5f, result.Depth);
        Assert.Equal(2611239u, result.Key);
#if CUO_DEVTOOLS
        // Impossible is separate evidence, never an exemption from raw split detection.
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(pieces, 10, Bounds, result, gpu, 0));
#endif
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnobstructedInterleavedEnvelopesAlwaysFindAnIntactPlacement(bool gpu)
    {
        var random = new Random(0x1650);
        for (int layout = 0; layout < 256; layout++)
        {
            var pieces = Enumerable.Range(1, random.Next(2, 9)).SelectMany(owner =>
            {
                float low = random.Next(195, 205), high = low + random.Next(1, 6);
                float anchor = random.Next(195, 210);
                var screen = new Point(owner * 10, 0);
                return new[] { new EffectOrderPiece(Bounds, low, 100, 7, owner, anchor, screen),
                    new EffectOrderPiece(Outside, high, 100, 7, owner, anchor, screen) };
            }).ToArray();
            var result = EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, [], true, gpu, 0, 1);
            Assert.NotEqual(EffectOrderDecision.ConflictImpossible, result.Decision);
            AssertIntactAndParity(pieces, [], 201.5f, 100, result, gpu, 0, 1);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConflictFallbackAndImpossiblePathsAllocateNothingAfterWarmup(bool gpu)
    {
        var pieces = Interleaved();
        EffectOrderPiece[] scenery =
        [
            new(Bounds, 199, 100, 7, 0, 0),
            new(Bounds, 202.01f, 100, 7, 0, 0),
            new(Bounds, 202, 101, 0, 0, 0)
        ];
        for (int warm = 0; warm < 128; warm++)
        {
            EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, [], true, gpu, 0, 10);
            EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, scenery, true, gpu, 0, 10);
        }
        int ordered = 0, impossible = 0;
        long allocated = AllocationAssert.AtMost(0, () =>
        {
            ordered = impossible = 0;
            for (int frame = 0; frame < 1024; frame++)
            {
                ordered += EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, [], true, gpu, 0, 10).Ordered ? 1 : 0;
                impossible += EffectMobileOrder.Resolve(Bounds, 201.5f, 100, pieces, scenery, true, gpu, 0, 10).Decision == EffectOrderDecision.ConflictImpossible ? 1 : 0;
            }
        });
        Assert.Equal(0, allocated);
        Assert.Equal(1024, ordered);
        Assert.Equal(1024, impossible);
    }

    private static void AssertIntactAndParity(EffectOrderPiece[] pieces, EffectOrderPiece[] scenery,
        float depth, int x, EffectOrderResult actual, bool gpu, uint camera, int source)
    {
        var other = EffectMobileOrder.Resolve(Bounds, depth, x, pieces, scenery, true, !gpu, camera, source);
        Assert.Equal(actual.Decision, other.Decision);
        Assert.Equal(actual.ChosenMobile, other.ChosenMobile);
        foreach (var unit in pieces.GroupBy(p => p.Owner))
        {
            bool pass = EffectMobileOrder.Passes(actual, unit.First(), gpu, camera);
            foreach (var piece in unit)
            {
                Assert.Equal(pass, EffectMobileOrder.Passes(actual, piece, gpu, camera));
                Assert.Equal(pass, EffectMobileOrder.Passes(other, piece, !gpu, camera));
            }
#if CUO_DEVTOOLS
            Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(pieces, unit.Key, Bounds, actual, gpu, camera));
            Assert.False(OrderInvariantRules.ParityMismatch(pieces, unit.Key, Bounds, actual, other, gpu, camera));
#endif
        }
    }
}
