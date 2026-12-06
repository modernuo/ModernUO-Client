using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

// effect_mobile_order: tight overlap, side from tile geometry, land floor (owner report F8).
[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileLandTests
{
    private static readonly Rectangle Effect = new(0, 0, 40, 40);
    private static readonly Rectangle Upper = new(0, 0, 40, 40);
    private static readonly Rectangle Lower = new(0, 100, 40, 40);

    private static EffectOrderPiece Strip(Rectangle bounds, float depth, float anchor = 202.28f, int tileSum = EffectMobileOrder.NoTileSum) =>
        new(bounds, depth, 100, 7, 1, anchor, default, tileSum);

    private static uint Camera => BakeJob.CameraDepthKey(200);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectAlreadyInFrontOfTheStripsItMeetsKeepsItsDepth(bool gpu)
    {
        // The unit's lower strip (204.28) does not meet the effect; the whole-unit rule pulled
        // this effect back to 204.29 or forward past it. Only the met strip constrains now.
        EffectOrderPiece[] strips = [Strip(Upper, 202.28f, anchor: 201), Strip(Lower, 204.28f, anchor: 201)];
        var result = EffectMobileOrder.Resolve(Effect, 203.79f, 100, strips, [], true, gpu, Camera);
        Assert.Equal(EffectOrderDecision.Unchanged, result.Decision);
        Assert.Equal(203.79f, result.Depth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectFarAheadIsNeverPulledBackToTheUnitEndpoint(bool gpu)
    {
        // Owner F8: an effect rows ahead whose rectangle meets the mount was snapped back to
        // max strip + 1, below the land of its own tile. It is already in front: unchanged.
        EffectOrderPiece[] strips = [Strip(Upper, 202.28f), Strip(Upper, 204.28f)];
        var result = EffectMobileOrder.Resolve(Effect, 206.79f, 100, strips, [], true, gpu, Camera);
        Assert.Equal(EffectOrderDecision.Unchanged, result.Decision);
        Assert.Equal(206.79f, result.Depth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveIsBoundedByTheStripsMeetingTheEffect(bool gpu)
    {
        EffectOrderPiece[] strips = [Strip(Upper, 202.28f, anchor: 201), Strip(Lower, 206.28f, anchor: 201)];
        var result = EffectMobileOrder.Resolve(Effect, 201.79f, 100, strips, [], true, gpu, Camera);
        Assert.Equal(EffectOrderDecision.Adjusted, result.Decision);
        // GPU moves one packed key (a tie lane), Legacy one scalar quantum.
        if (!gpu) Assert.Equal(202.29f, result.Depth, 3);
        Assert.True(EffectMobileOrder.Passes(result, strips[0], gpu, Camera));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiagonalAheadIsInFrontEvenWhenTheStepRaisesTheAnchor(bool gpu)
    {
        // Mid-step the mobile's depth moves one tile ahead (anchor 203.28) while its tile sum is
        // 200. A ground effect one diagonal ahead (sum 201, depth 202.79) is in front of it.
        EffectOrderPiece[] strips = [Strip(Upper, 203.28f, 203.28f, 200), Strip(Upper, 205.28f, 203.28f, 200)];
        var depthRule = EffectMobileOrder.Resolve(Effect, 202.79f, 100, strips, [], true, gpu, Camera);
        Assert.Equal(EffectOrderDecision.Unchanged, depthRule.Decision);
        var geometry = EffectMobileOrder.Resolve(Effect, 202.79f, 100, strips, [], true, gpu, Camera, effectTileSum: 201);
        Assert.Equal(EffectOrderDecision.Adjusted, geometry.Decision);
        Assert.All(strips, s => Assert.True(EffectMobileOrder.Passes(geometry, s, gpu, Camera)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiagonalBehindIsBehindAndSameDiagonalUsesTheAnchor(bool gpu)
    {
        EffectOrderPiece[] strips = [Strip(Upper, 202.28f, 202.28f, 200)];
        var behind = EffectMobileOrder.Resolve(Effect, 203f, 100, strips, [], true, gpu, Camera, effectTileSum: 199);
        Assert.Equal(EffectOrderDecision.Adjusted, behind.Decision);
        Assert.False(EffectMobileOrder.Passes(behind, strips[0], gpu, Camera));
        var same = EffectMobileOrder.Resolve(Effect, 203f, 100, strips, [], true, gpu, Camera, effectTileSum: 200);
        Assert.Equal(EffectOrderDecision.Unchanged, same.Decision);
    }

    [Theory]
    [InlineData(false, 202.5f, true)]
    [InlineData(true, 202.5f, true)]
    [InlineData(false, 202.0f, false)]
    [InlineData(true, 202.0f, false)]
    public void LoweringThroughItsOwnLandIsBlocked(bool gpu, float ownLand, bool blocked)
    {
        // Requested behind (tile sum 199 < 200) and above the met strip: the move lowers it to
        // 202.27. Land at 202.5 would cover it (the V cut); the original depth is kept.
        var frame = new EffectMobileFrame { LandDepthForTests = (x, y) => x == 100 && y == 99 ? ownLand : float.NaN };
        EffectMobileOrderQueryTests.Install(frame, gpu, Camera, [Strip(Upper, 202.28f, 202.28f, 200)], []);
        var result = frame.Resolve(Effect, 203f, 100, true, gpu, y: 99);
        if (blocked)
        {
            Assert.Equal(EffectOrderDecision.LandFloorBlocked, result.Decision);
            Assert.Equal(203f, result.Depth);
            Assert.False(result.Ordered);
        }
        else
        {
            Assert.Equal(EffectOrderDecision.Adjusted, result.Decision);
            Assert.Equal(gpu ? 202.28f : 202.27f, result.Depth, 3);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LandAheadCountsAndRaisesNeverCross(bool gpu)
    {
        var frame = new EffectMobileFrame { LandDepthForTests = (x, y) => x == 101 && y == 99 ? 202.5f : float.NaN };
        EffectMobileOrderQueryTests.Install(frame, gpu, Camera, [], []);
        Assert.Equal(1, frame.LandCrossing(100, 99, 203f, 202.27f));
        Assert.Equal(0, frame.LandCrossing(100, 99, 202.27f, 203f));
        Assert.Equal(0, frame.LandCrossing(100, 99, 202.4f, 202.3f));
        Assert.Equal(0, frame.LandCrossing(100, 98, 203f, 202.27f));
    }
}
