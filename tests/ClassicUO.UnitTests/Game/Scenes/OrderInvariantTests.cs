#if CUO_DEVTOOLS
using ClassicUO.OrderDiagnostics;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public class OrderInvariantTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlappingMobileRequiresWholeUnitAndConflictSceneryUsesChosenEnvelope(bool gpu)
    {
        var bounds = new Rectangle(0, 0, 20, 20);
        EffectOrderPiece[] pieces =
        [
            new(bounds, 200, 100, 7, 1, 200),
            new(new Rectangle(0, 40, 20, 20), 202, 100, 7, 1, 200),
            new(bounds, 204, 100, 7, 2, 204)
        ];
        var split = new EffectOrderResult(201, EffectMobileOrder.Key(201, 100, 7), EffectOrderDecision.Unchanged);
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(pieces, 1, bounds, split, gpu, 0));
        var original = new EffectOrderResult(201.5f, EffectMobileOrder.Key(201.5f, 100, 7), EffectOrderDecision.Unchanged);
        var resolved = new EffectOrderResult(202.01f, EffectMobileOrder.Key(202, 100, 7) + 1,
            EffectOrderDecision.ConflictResolvedByNearest, 1);
        EffectOrderPiece[] scenery = [new(bounds, 203, 100, 7, 0, 0)];
        Assert.Equal(0, OrderInvariantRules.Crossings(pieces, scenery, 2, bounds, original, resolved, gpu, 0));
    }

    // Removing the per-strip comparison must lose the deliberately split control.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectsSplitOnlyAmongOverlappingStrips(bool gpu)
    {
        OrderStrip[] strips =
        [
            new(new Rectangle(0, 0, 20, 20), 201, 100, 7),
            new(new Rectangle(0, 20, 20, 20), 203, 100, 7),
            new(new Rectangle(50, 0, 20, 40), 205, 100, 7)
        ];
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(strips, new Rectangle(0, 0, 20, 40), 202, 100, 7, gpu));
        Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(strips, new Rectangle(0, 0, 20, 20), 202, 100, 7, gpu));
        Assert.Equal(OrderVerdict.Disjoint, OrderInvariantRules.Evaluate(strips, new Rectangle(80, 0, 20, 20), 202, 100, 7, gpu));
    }

    [Fact]
    public void EqualityPassesAcrossGpuPrimaryDepthLanes()
    {
        Assert.True(OrderInvariantRules.Passes(201, 99, 7, 201, 100, 7, false));
        Assert.True(OrderInvariantRules.Passes(201, 99, 7, 201, 100, 7, true));
        Assert.True(OrderInvariantRules.Passes(201, 100, 7, 201, 100, 7, true));
    }

    [Fact]
    public void AllowListRequiresExactNamedCategoryAndPartner()
    {
        Assert.True(OrderInvariantRules.IsAllowed(OrderCategory.MobileStrips, OrderPartner.Static, "mobile_wall_order"));
        Assert.False(OrderInvariantRules.IsAllowed(OrderCategory.MobileStrips, OrderPartner.Effect, "mobile_wall_order"));
        Assert.False(OrderInvariantRules.IsAllowed(OrderCategory.ItemStacks, OrderPartner.Static, "mobile_wall_order"));
        Assert.False(OrderInvariantRules.IsAllowed(OrderCategory.MobileStrips, OrderPartner.Static, "anything"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosedStripRangeCannotPlaceEffectBehindEveryStrip(bool gpu)
    {
        // The design's fixture: an effect at 201.79 overlaps strips at 200.28 and 202.28.
        OrderStrip[] strips =
        [
            new(new Rectangle(0, 0, 20, 20), 200.28f, 100, 7),
            new(new Rectangle(0, 20, 20, 20), 202.28f, 100, 7)
        ];
        var bounds = new Rectangle(0, 0, 20, 40);
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(strips, bounds, 201.79f, 100, 7, gpu));
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(strips, bounds, 200.28f, 100, 7, gpu));
        Assert.False(OrderInvariantRules.Passes(200.27f, 100, 7, 200.28f, 100, 7, gpu));
        Assert.False(OrderInvariantRules.Passes(200.27f, 100, 7, 202.28f, 100, 7, gpu));
        // Every value in the closed interval still passes the minimum-depth strip.
        for (int d = 20028; d <= 20228; d++)
            Assert.True(OrderInvariantRules.Passes(d / 100f, 100, 7, 200.28f, 100, 7, gpu));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PieceVerdictGroupsOwnersAndUsesSubmittedKey(bool gpu)
    {
        EffectOrderPiece[] pieces =
        [
            new(new Rectangle(0, 0, 20, 20), 201, 100, 7, 1, 202),
            new(new Rectangle(0, 20, 20, 20), 203, 100, 7, 1, 202),
            new(new Rectangle(0, 0, 20, 40), 205, 100, 7, 2, 206)
        ];
        var bounds = new Rectangle(0, 0, 20, 40);
        var old = EffectMobileOrder.Resolve(bounds, 202, 100, pieces, [], false, gpu, 0);
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(pieces, 1, bounds, old, gpu, 0));
        Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(pieces, 2, bounds, old, gpu, 0));
        var adjusted = EffectMobileOrder.Resolve(bounds, 202, 100, System.MemoryExtensions.AsSpan(pieces, 0, 2), [], true, gpu, 0);
        Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(pieces, 1, bounds, adjusted, gpu, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneryCrossingOnlyCountsOutsideMobileEnvelope(bool gpu)
    {
        var bounds = new Rectangle(0, 0, 20, 40);
        EffectOrderPiece[] pieces =
        [
            new(bounds, 201, 100, 7, 1, 202),
            new(bounds, 203, 100, 7, 1, 202)
        ];
        var original = new EffectOrderResult(202, EffectMobileOrder.Key(202, 100, 7), EffectOrderDecision.Unchanged);
        var behind = new EffectOrderResult(200.99f, EffectMobileOrder.Key(200.99f, 100, 7), EffectOrderDecision.Adjusted);
        EffectOrderPiece[] scenery = [new(bounds, 202, 100, 7, 0, 0)];
        Assert.Equal(0, OrderInvariantRules.Crossings(pieces, scenery, 1, bounds, original, behind, gpu, 0));
        scenery[0] = new(bounds, 201, 100, 7, 0, 0);
        Assert.Equal(1, OrderInvariantRules.Crossings(pieces, scenery, 1, bounds, original, behind, gpu, 0));
    }
    [Fact]
    public void ActiveGpuVerdictIncludesWindowSaturation()
    {
        var bounds = new Rectangle(0, 0, 20, 40);
        EffectOrderPiece[] pieces =
        [
            new(bounds, 100000, 100, 7, 1, 100001),
            new(bounds, 100002, 100, 7, 1, 100001)
        ];
        var effect = new EffectOrderResult(100001, EffectMobileOrder.Key(100001, 100, 7), EffectOrderDecision.Unchanged);
        Assert.Equal(OrderVerdict.Split, OrderInvariantRules.Evaluate(pieces, 1, bounds, effect, false, 0));
        Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(pieces, 1, bounds, effect, true, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrontGapCrossingUsesInclusiveRendererTie(bool gpu)
    {
        var bounds = new Rectangle(0, 0, 20, 40);
        EffectOrderPiece[] pieces = [new(bounds, 201, 100, 7, 1, 200)];
        var original = new EffectOrderResult(200, EffectMobileOrder.Key(200, 100, 7), EffectOrderDecision.Unchanged);
        var front = new EffectOrderResult(201.01f, EffectMobileOrder.Key(201.01f, 100, 7), EffectOrderDecision.Adjusted);
        EffectOrderPiece[] scenery = [new(bounds, 201.01f, 100, 7, 0, 0)];
        Assert.Equal(1, OrderInvariantRules.Crossings(pieces, scenery, 1, bounds, original, front, gpu, 0));
        Assert.Equal(0, OrderInvariantRules.Crossings(pieces, scenery, 1, bounds, original, original, gpu, 0));
    }
    [Fact]
    public void ParityIncludesPromotedPrimaryTieAndExplicitOrderedKey()
    {
        var bounds = new Rectangle(0, 0, 20, 40);
        EffectOrderPiece[] pieces = [new(bounds, 201, 100, 7, 1, 202)];
        var effect = new EffectOrderResult(201, EffectMobileOrder.Key(201, 99, 7), EffectOrderDecision.Unchanged);
        Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(pieces, 1, bounds, effect, false, 0));
        Assert.Equal(OrderVerdict.Uniform, OrderInvariantRules.Evaluate(pieces, 1, bounds, effect, true, 0));
        Assert.False(OrderInvariantRules.ParityMismatch(pieces, 1, bounds, effect, effect, true, 0));
        var ordered = effect with { Decision = EffectOrderDecision.Adjusted };
        Assert.True(OrderInvariantRules.ParityMismatch(pieces, 1, bounds, ordered, effect, true, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneryGapUsesOnlyTheStripsMeetingTheEffect(bool gpu)
    {
        var bounds = new Rectangle(0, 0, 20, 20);
        EffectOrderPiece[] pieces =
        [
            new(bounds, 200, 100, 7, 1, 201),
            new(new Rectangle(0, 40, 20, 20), 202, 100, 7, 1, 201)
        ];
        EffectOrderPiece[] scenery = [new(bounds, 201, 100, 7, 0, 0)];
        var old = new EffectOrderResult(201.5f, EffectMobileOrder.Key(201.5f, 100, 7), EffectOrderDecision.Unchanged);
        var front = new EffectOrderResult(202.01f, EffectMobileOrder.Key(202, 100, 7) + 1, EffectOrderDecision.Adjusted);
        // Tight overlap: the lower strip does not meet the effect, so the move is bounded by the
        // upper strip (200) and scenery at 201 lies outside that gap.
        Assert.Equal(1, OrderInvariantRules.Crossings(pieces, scenery, 1, bounds, old, front, gpu, 0));
    }
}
#endif
